using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Latch.App.Native;
using Latch.Core.Regions;

namespace Latch.App.Services;

/// <summary>
/// DXGI Desktop Duplication capture. Copies only dirty output regions into a
/// reusable CPU bitmap, then scales the monitor work area into the stage thumbnail.
/// </summary>
internal sealed class DxgiDesktopDuplicationCapture : IDisposable
{
    private const int DxgiErrorWaitTimeout = unchecked((int)0x887A0027);
    private const int DxgiErrorAccessLost = unchecked((int)0x887A0026);
    private const int D3D11SdkVersion = 7;
    private const uint D3D11CreateDeviceBgraSupport = 0x20;
    private const int D3DDriverTypeHardware = 1;
    private const int D3D11UsageStaging = 3;
    private const uint D3D11CpuAccessRead = 0x20000;
    private const int D3D11MapRead = 1;
    private const int DxgiFormatB8G8R8A8Unorm = 87;

    private readonly Dictionary<string, OutputSession> _sessions = new(StringComparer.OrdinalIgnoreCase);
    private ID3D11Device? _device;
    private ID3D11DeviceContext? _context;
    private bool _disposed;
    private bool _deviceFailed;
    public bool LastAcquireWasIdle { get; private set; }

    public bool TryCaptureWorkArea(
        MonitorInfoDto monitor,
        Bitmap thumb,
        double scale)
    {
        LastAcquireWasIdle = false;
        if (_disposed || _deviceFailed)
        {
            return false;
        }

        try
        {
            if (!EnsureDevice())
            {
                return false;
            }

            var session = GetOrCreateSession(monitor);
            if (session is null)
            {
                return false;
            }

            if (!session.AcquireAndUpdate())
            {
                LastAcquireWasIdle = session.HasFrame;
                return false;
            }

            ScaleWorkAreaToThumb(session.DesktopBitmap, monitor, thumb, scale);
            return true;
        }
        catch
        {
            ResetSessions();
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ResetSessions();
        ReleaseCom(ref _context);
        ReleaseCom(ref _device);
    }

    private bool EnsureDevice()
    {
        if (_device is not null && _context is not null)
        {
            return true;
        }

        var hr = D3D11CreateDevice(
            IntPtr.Zero,
            D3DDriverTypeHardware,
            IntPtr.Zero,
            D3D11CreateDeviceBgraSupport,
            IntPtr.Zero,
            0,
            D3D11SdkVersion,
            out var devicePtr,
            out _,
            out var contextPtr);
        if (hr < 0 || devicePtr == IntPtr.Zero || contextPtr == IntPtr.Zero)
        {
            _deviceFailed = true;
            return false;
        }

        _device = (ID3D11Device)Marshal.GetObjectForIUnknown(devicePtr);
        _context = (ID3D11DeviceContext)Marshal.GetObjectForIUnknown(contextPtr);
        Marshal.Release(devicePtr);
        Marshal.Release(contextPtr);
        return true;
    }

    private OutputSession? GetOrCreateSession(MonitorInfoDto monitor)
    {
        if (_sessions.TryGetValue(monitor.Key, out var existing) && existing.Matches(monitor))
        {
            return existing;
        }

        existing?.Dispose();
        _sessions.Remove(monitor.Key);

        if (_device is null || _context is null)
        {
            return null;
        }

        var created = OutputSession.TryCreate(_device, _context, monitor);
        if (created is null)
        {
            return null;
        }

        _sessions[monitor.Key] = created;
        return created;
    }

    private void ResetSessions()
    {
        foreach (var session in _sessions.Values)
        {
            session.Dispose();
        }

        _sessions.Clear();
    }

    private static void ScaleWorkAreaToThumb(
        Bitmap desktop,
        MonitorInfoDto monitor,
        Bitmap thumb,
        double scale)
    {
        var srcX = (int)Math.Round(monitor.WorkArea.X - monitor.Bounds.X);
        var srcY = (int)Math.Round(monitor.WorkArea.Y - monitor.Bounds.Y);
        var srcW = (int)Math.Round(monitor.WorkArea.Width);
        var srcH = (int)Math.Round(monitor.WorkArea.Height);
        srcX = Math.Clamp(srcX, 0, Math.Max(0, desktop.Width - 1));
        srcY = Math.Clamp(srcY, 0, Math.Max(0, desktop.Height - 1));
        srcW = Math.Clamp(srcW, 1, desktop.Width - srcX);
        srcH = Math.Clamp(srcH, 1, desktop.Height - srcY);

        using var g = Graphics.FromImage(thumb);
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Low;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
        g.DrawImage(
            desktop,
            new Rectangle(0, 0, thumb.Width, thumb.Height),
            new Rectangle(srcX, srcY, srcW, srcH),
            GraphicsUnit.Pixel);
        _ = scale;
    }

    private static T QueryInterface<T>(object com)
        where T : class
    {
        var unk = Marshal.GetIUnknownForObject(com);
        try
        {
            var iid = typeof(T).GUID;
            var hr = Marshal.QueryInterface(unk, in iid, out var ptr);
            if (hr < 0 || ptr == IntPtr.Zero)
            {
                throw new InvalidCastException($"QueryInterface failed for {typeof(T).Name}.");
            }

            try
            {
                return (T)Marshal.GetObjectForIUnknown(ptr);
            }
            finally
            {
                Marshal.Release(ptr);
            }
        }
        finally
        {
            Marshal.Release(unk);
        }
    }

    private static void ReleaseCom<T>(ref T? com)
        where T : class
    {
        if (com is null)
        {
            return;
        }

        try
        {
            Marshal.FinalReleaseComObject(com);
        }
        catch
        {
            // Best-effort COM release.
        }

        com = null;
    }

    private sealed class OutputSession : IDisposable
    {
        private readonly ID3D11Device _device;
        private readonly ID3D11DeviceContext _context;
        private readonly IDXGIOutputDuplication _duplication;
        private readonly string _monitorKey;
        private readonly IntPtr _monitorHandle;
        private ID3D11Texture2D? _staging;
        private Bitmap? _desktop;
        private int _width;
        private int _height;
        private bool _hasFrame;

        private OutputSession(
            ID3D11Device device,
            ID3D11DeviceContext context,
            IDXGIOutputDuplication duplication,
            MonitorInfoDto monitor,
            int width,
            int height)
        {
            _device = device;
            _context = context;
            _duplication = duplication;
            _monitorKey = monitor.Key;
            _monitorHandle = monitor.Handle;
            _width = width;
            _height = height;
        }

        public bool HasFrame => _hasFrame;

        public Bitmap DesktopBitmap =>
            _desktop ?? throw new InvalidOperationException("DXGI desktop bitmap is not ready.");

        public bool Matches(MonitorInfoDto monitor) =>
            string.Equals(_monitorKey, monitor.Key, StringComparison.OrdinalIgnoreCase)
            && _monitorHandle == monitor.Handle
            && _width == (int)Math.Round(monitor.Bounds.Width)
            && _height == (int)Math.Round(monitor.Bounds.Height);

        public static OutputSession? TryCreate(
            ID3D11Device device,
            ID3D11DeviceContext context,
            MonitorInfoDto monitor)
        {
            IDXGIDevice? dxgiDevice = null;
            IDXGIAdapter? adapter = null;
            try
            {
                dxgiDevice = QueryInterface<IDXGIDevice>(device);
                if (dxgiDevice.GetAdapter(out var adapterPtr) < 0 || adapterPtr == IntPtr.Zero)
                {
                    return null;
                }

                adapter = (IDXGIAdapter)Marshal.GetObjectForIUnknown(adapterPtr);
                Marshal.Release(adapterPtr);

                for (uint i = 0; ; i++)
                {
                    var hr = adapter.EnumOutputs(i, out var outputPtr);
                    if (hr < 0 || outputPtr == IntPtr.Zero)
                    {
                        break;
                    }

                    try
                    {
                        var output = (IDXGIOutput)Marshal.GetObjectForIUnknown(outputPtr);
                        try
                        {
                            if (output.GetDesc(out var desc) < 0 || desc.Monitor != monitor.Handle)
                            {
                                continue;
                            }

                            var output1 = QueryInterface<IDXGIOutput1>(output);
                            var deviceUnk = Marshal.GetIUnknownForObject(device);
                            int dupHr;
                            IntPtr dupPtr;
                            try
                            {
                                dupHr = output1.DuplicateOutput(deviceUnk, out dupPtr);
                            }
                            finally
                            {
                                Marshal.Release(deviceUnk);
                                Marshal.FinalReleaseComObject(output1);
                            }
                            if (dupHr < 0 || dupPtr == IntPtr.Zero)
                            {
                                return null;
                            }

                            var duplication = (IDXGIOutputDuplication)Marshal.GetObjectForIUnknown(dupPtr);
                            Marshal.Release(dupPtr);
                            var width = Math.Max(1, desc.DesktopCoordinates.Right - desc.DesktopCoordinates.Left);
                            var height = Math.Max(1, desc.DesktopCoordinates.Bottom - desc.DesktopCoordinates.Top);
                            return new OutputSession(device, context, duplication, monitor, width, height);
                        }
                        finally
                        {
                            Marshal.FinalReleaseComObject(output);
                        }
                    }
                    finally
                    {
                        Marshal.Release(outputPtr);
                    }
                }

                return null;
            }
            finally
            {
                if (adapter is not null)
                {
                    Marshal.FinalReleaseComObject(adapter);
                }

                if (dxgiDevice is not null)
                {
                    Marshal.FinalReleaseComObject(dxgiDevice);
                }
            }
        }

        public bool AcquireAndUpdate()
        {
            var hr = _duplication.AcquireNextFrame(0, out var frameInfo, out var resourcePtr);
            if (hr == DxgiErrorWaitTimeout)
            {
                return false;
            }

            if (hr == DxgiErrorAccessLost || hr < 0 || resourcePtr == IntPtr.Zero)
            {
                throw new InvalidOperationException("DXGI duplication lost.");
            }

            try
            {
                if (frameInfo.LastPresentTime == 0 && _hasFrame)
                {
                    return false;
                }

                var resource = (IDXGIResource)Marshal.GetObjectForIUnknown(resourcePtr);
                ID3D11Texture2D? frameTex = null;
                try
                {
                    frameTex = QueryInterface<ID3D11Texture2D>(resource);
                    EnsureSurfaces();
                    _context.CopyResource(_staging!, frameTex!);

                    var dirty = ReadDirtyRects(frameInfo.TotalMetadataBufferSize);
                    CopyMappedDirtyRects(dirty);
                    _hasFrame = true;
                    return true;
                }
                finally
                {
                    if (frameTex is not null)
                    {
                        Marshal.FinalReleaseComObject(frameTex);
                    }

                    Marshal.FinalReleaseComObject(resource);
                }
            }
            finally
            {
                Marshal.Release(resourcePtr);
                _duplication.ReleaseFrame();
            }
        }

        public void Dispose()
        {
            _desktop?.Dispose();
            _desktop = null;
            ReleaseCom(ref _staging);
            try
            {
                Marshal.FinalReleaseComObject(_duplication);
            }
            catch
            {
                // Ignore.
            }
        }

        private void EnsureSurfaces()
        {
            if (_staging is not null && _desktop is not null)
            {
                return;
            }

            var desc = new D3D11Texture2DDesc
            {
                Width = (uint)_width,
                Height = (uint)_height,
                MipLevels = 1,
                ArraySize = 1,
                Format = DxgiFormatB8G8R8A8Unorm,
                SampleDesc = new DxgiSampleDesc { Count = 1, Quality = 0 },
                Usage = D3D11UsageStaging,
                BindFlags = 0,
                CPUAccessFlags = D3D11CpuAccessRead,
                MiscFlags = 0,
            };

            var hr = _device.CreateTexture2D(ref desc, IntPtr.Zero, out var stagingPtr);
            if (hr < 0 || stagingPtr == IntPtr.Zero)
            {
                throw new InvalidOperationException("Could not create DXGI staging texture.");
            }

            _staging = (ID3D11Texture2D)Marshal.GetObjectForIUnknown(stagingPtr);
            Marshal.Release(stagingPtr);
            _desktop = new Bitmap(_width, _height, PixelFormat.Format32bppRgb);
        }

        private List<NativeMethods.Rect> ReadDirtyRects(uint metadataBytes)
        {
            var rects = new List<NativeMethods.Rect>();
            if (metadataBytes == 0)
            {
                rects.Add(new NativeMethods.Rect { Left = 0, Top = 0, Right = _width, Bottom = _height });
                return rects;
            }

            var buffer = Marshal.AllocHGlobal((int)metadataBytes);
            try
            {
                var hr = _duplication.GetFrameDirtyRects(metadataBytes, buffer, out var required);
                if (hr < 0 || required == 0)
                {
                    rects.Add(new NativeMethods.Rect { Left = 0, Top = 0, Right = _width, Bottom = _height });
                    return rects;
                }

                var count = (int)(required / Marshal.SizeOf<NativeMethods.Rect>());
                for (var i = 0; i < count; i++)
                {
                    var rect = Marshal.PtrToStructure<NativeMethods.Rect>(
                        buffer + (i * Marshal.SizeOf<NativeMethods.Rect>()));
                    if (rect.Right > rect.Left && rect.Bottom > rect.Top)
                    {
                        rects.Add(rect);
                    }
                }

                if (rects.Count == 0)
                {
                    rects.Add(new NativeMethods.Rect { Left = 0, Top = 0, Right = _width, Bottom = _height });
                }

                return rects;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        private void CopyMappedDirtyRects(List<NativeMethods.Rect> dirty)
        {
            if (_staging is null || _desktop is null)
            {
                return;
            }

            var hr = _context.Map(_staging, 0, D3D11MapRead, 0, out var mapped);
            if (hr < 0)
            {
                throw new InvalidOperationException("Could not map DXGI staging texture.");
            }

            try
            {
                var bits = _desktop.LockBits(
                    new Rectangle(0, 0, _width, _height),
                    ImageLockMode.WriteOnly,
                    PixelFormat.Format32bppRgb);
                try
                {
                    foreach (var rect in dirty)
                    {
                        var left = Math.Clamp(rect.Left, 0, _width);
                        var top = Math.Clamp(rect.Top, 0, _height);
                        var right = Math.Clamp(rect.Right, 0, _width);
                        var bottom = Math.Clamp(rect.Bottom, 0, _height);
                        var copyW = right - left;
                        if (copyW <= 0)
                        {
                            continue;
                        }

                        for (var y = top; y < bottom; y++)
                        {
                            var src = mapped.PData + (y * (int)mapped.RowPitch) + (left * 4);
                            var dst = bits.Scan0 + (y * bits.Stride) + (left * 4);
                            unsafe
                            {
                                Buffer.MemoryCopy(
                                    src.ToPointer(),
                                    dst.ToPointer(),
                                    copyW * 4,
                                    copyW * 4);
                            }
                        }
                    }
                }
                finally
                {
                    _desktop.UnlockBits(bits);
                }
            }
            finally
            {
                _context.Unmap(_staging, 0);
            }
        }
    }

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(
        IntPtr adapter,
        int driverType,
        IntPtr software,
        uint flags,
        IntPtr featureLevels,
        uint featureLevelCount,
        uint sdkVersion,
        out IntPtr device,
        out int featureLevel,
        out IntPtr immediateContext);

    [StructLayout(LayoutKind.Sequential)]
    private struct DxgiSampleDesc
    {
        public uint Count;
        public uint Quality;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11Texture2DDesc
    {
        public uint Width;
        public uint Height;
        public uint MipLevels;
        public uint ArraySize;
        public int Format;
        public DxgiSampleDesc SampleDesc;
        public int Usage;
        public uint BindFlags;
        public uint CPUAccessFlags;
        public uint MiscFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11MappedSubresource
    {
        public IntPtr PData;
        public uint RowPitch;
        public uint DepthPitch;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DxgiOutputDesc
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
        public NativeMethods.Rect DesktopCoordinates;
        public int AttachedToDesktop;
        public int Rotation;
        public IntPtr Monitor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DxgiOutduplFrameInfo
    {
        public long LastPresentTime;
        public long LastMouseUpdateTime;
        public uint AccumulatedFrames;
        public int RectsCoalesced;
        public int ProtectedContentMaskedOut;
        public DxgiOutduplPointerPosition PointerPosition;
        public uint TotalMetadataBufferSize;
        public uint PointerShapeBufferSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DxgiOutduplPointerPosition
    {
        public NativeMethods.POINT Point;
        public int Visible;
    }

    [ComImport]
    [Guid("db6f6ddb-ac77-4e88-8253-819df9bbf140")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ID3D11Device
    {
        void CreateBuffer();
        void CreateTexture1D();
        [PreserveSig] int CreateTexture2D(ref D3D11Texture2DDesc desc, IntPtr initialData, out IntPtr texture);
        void CreateTexture3D();
        void CreateShaderResourceView();
        void CreateUnorderedAccessView();
        void CreateRenderTargetView();
        void CreateDepthStencilView();
        void CreateInputLayout();
        void CreateVertexShader();
        void CreateGeometryShader();
        void CreateGeometryShaderWithStreamOutput();
        void CreatePixelShader();
        void CreateHullShader();
        void CreateDomainShader();
        void CreateComputeShader();
        void CreateClassLinkage();
        void CreateBlendState();
        void CreateDepthStencilState();
        void CreateRasterizerState();
        void CreateSamplerState();
        void CreateQuery();
        void CreatePredicate();
        void CreateCounter();
        void CreateDeferredContext();
        void OpenSharedResource();
        void CheckFormatSupport();
        void CheckMultisampleQualityLevels();
        void CheckCounterInfo();
        void CheckCounter();
        void CheckFeatureSupport();
        void GetPrivateData();
        void SetPrivateData();
        void SetPrivateDataInterface();
        void GetFeatureLevel();
        void GetCreationFlags();
        void GetDeviceRemovedReason();
        void GetImmediateContext();
        void SetExceptionMode();
        void GetExceptionMode();
    }

    [ComImport]
    [Guid("c0bfa96c-e089-44fb-8eaf-26f8796190da")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ID3D11DeviceContext
    {
        void GetDevice();
        void GetPrivateData();
        void SetPrivateData();
        void SetPrivateDataInterface();
        void VSSetConstantBuffers();
        void PSSetShaderResources();
        void PSSetShader();
        void PSSetSamplers();
        void VSSetShader();
        void DrawIndexed();
        void Draw();
        [PreserveSig] int Map(ID3D11Texture2D resource, uint subresource, int mapType, uint mapFlags, out D3D11MappedSubresource mapped);
        void Unmap(ID3D11Texture2D resource, uint subresource);
        void PSSetConstantBuffers();
        void IASetInputLayout();
        void IASetVertexBuffers();
        void IASetIndexBuffer();
        void DrawIndexedInstanced();
        void DrawInstanced();
        void GSSetConstantBuffers();
        void GSSetShader();
        void IASetPrimitiveTopology();
        void VSSetShaderResources();
        void VSSetSamplers();
        void Begin();
        void End();
        void GetData();
        void SetPredication();
        void GSSetShaderResources();
        void GSSetSamplers();
        void OMSetRenderTargets();
        void OMSetRenderTargetsAndUnorderedAccessViews();
        void OMSetBlendState();
        void OMSetDepthStencilState();
        void SOSetTargets();
        void DrawAuto();
        void DrawIndexedInstancedIndirect();
        void DrawInstancedIndirect();
        void Dispatch();
        void DispatchIndirect();
        void RSSetState();
        void RSSetViewports();
        void RSSetScissorRects();
        void CopySubresourceRegion();
        void CopyResource(ID3D11Texture2D dst, ID3D11Texture2D src);
        void UpdateSubresource();
        void CopyStructureCount();
        void ClearRenderTargetView();
        void ClearUnorderedAccessViewUint();
        void ClearUnorderedAccessViewFloat();
        void ClearDepthStencilView();
        void GenerateMips();
        void SetResourceMinLOD();
        void GetResourceMinLOD();
        void ResolveSubresource();
        void ExecuteCommandList();
        void HSSetShaderResources();
        void HSSetShader();
        void HSSetSamplers();
        void HSSetConstantBuffers();
        void DSSetShaderResources();
        void DSSetShader();
        void DSSetSamplers();
        void DSSetConstantBuffers();
        void CSSetShaderResources();
        void CSSetUnorderedAccessViews();
        void CSSetShader();
        void CSSetSamplers();
        void CSSetConstantBuffers();
        void VSGetConstantBuffers();
        void PSGetShaderResources();
        void PSGetShader();
        void PSGetSamplers();
        void VSGetShader();
        void PSGetConstantBuffers();
        void IAGetInputLayout();
        void IAGetVertexBuffers();
        void IAGetIndexBuffer();
        void GSGetConstantBuffers();
        void GSGetShader();
        void IAGetPrimitiveTopology();
        void VSGetShaderResources();
        void VSGetSamplers();
        void GetPredication();
        void GSGetShaderResources();
        void GSGetSamplers();
        void OMGetRenderTargets();
        void OMGetRenderTargetsAndUnorderedAccessViews();
        void OMGetBlendState();
        void OMGetDepthStencilState();
        void SOGetTargets();
        void RSGetState();
        void RSGetViewports();
        void RSGetScissorRects();
        void HSGetShaderResources();
        void HSGetShader();
        void HSGetSamplers();
        void HSGetConstantBuffers();
        void DSGetShaderResources();
        void DSGetShader();
        void DSGetSamplers();
        void DSGetConstantBuffers();
        void CSGetShaderResources();
        void CSGetUnorderedAccessViews();
        void CSGetShader();
        void CSGetSamplers();
        void CSGetConstantBuffers();
        void ClearState();
        void Flush();
        void GetType();
        void GetContextFlags();
        void FinishCommandList();
    }

    [ComImport]
    [Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ID3D11Texture2D
    {
        void GetDevice();
        void GetPrivateData();
        void SetPrivateData();
        void SetPrivateDataInterface();
        void GetType();
        void SetEvictionPriority();
        void GetEvictionPriority();
        void GetDesc(out D3D11Texture2DDesc desc);
    }

    [ComImport]
    [Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIDevice
    {
        void SetPrivateData();
        void SetPrivateDataInterface();
        void GetPrivateData();
        void GetParent();
        [PreserveSig] int GetAdapter(out IntPtr adapter);
        void QueryResourceResidency();
        void SetGPUThreadPriority();
        void GetGPUThreadPriority();
    }

    [ComImport]
    [Guid("2411e7e1-12ac-4ccf-bd14-9798e8534dc0")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIAdapter
    {
        void SetPrivateData();
        void SetPrivateDataInterface();
        void GetPrivateData();
        void GetParent();
        [PreserveSig] int EnumOutputs(uint output, out IntPtr dxgiOutput);
        void GetDesc();
        void CheckInterfaceSupport();
    }

    [ComImport]
    [Guid("ae02eedb-c735-4690-8d52-5a8dc20213aa")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIOutput
    {
        void SetPrivateData();
        void SetPrivateDataInterface();
        void GetPrivateData();
        void GetParent();
        [PreserveSig] int GetDesc(out DxgiOutputDesc desc);
        void GetDisplayModeList();
        void FindClosestMatchingMode();
        void WaitForVBlank();
        void TakeOwnership();
        void ReleaseOwnership();
        void GetGammaControlCapabilities();
        void SetGammaControl();
        void GetGammaControl();
        void SetDisplaySurface();
        void GetDisplaySurfaceData();
        void GetFrameStatistics();
    }

    [ComImport]
    [Guid("00cddea8-939b-4b83-a340-a685226666cc")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIOutput1
    {
        void SetPrivateData();
        void SetPrivateDataInterface();
        void GetPrivateData();
        void GetParent();
        void GetDesc();
        void GetDisplayModeList();
        void FindClosestMatchingMode();
        void WaitForVBlank();
        void TakeOwnership();
        void ReleaseOwnership();
        void GetGammaControlCapabilities();
        void SetGammaControl();
        void GetGammaControl();
        void SetDisplaySurface();
        void GetDisplaySurfaceData();
        void GetFrameStatistics();
        void GetDisplayModeList1();
        void FindClosestMatchingMode1();
        void GetDisplaySurfaceData1();
        [PreserveSig] int DuplicateOutput(IntPtr device, out IntPtr duplication);
    }

    [ComImport]
    [Guid("191cfac3-a341-470d-b26e-a864f428319c")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIOutputDuplication
    {
        void SetPrivateData();
        void SetPrivateDataInterface();
        void GetPrivateData();
        void GetParent();
        void GetDesc();
        [PreserveSig] int AcquireNextFrame(uint timeoutMs, out DxgiOutduplFrameInfo frameInfo, out IntPtr desktopResource);
        [PreserveSig] int GetFrameDirtyRects(uint dirtyRectsBufferSize, IntPtr dirtyRectsBuffer, out uint dirtyRectsBufferSizeRequired);
        void GetFrameMoveRects();
        void GetFramePointerShape();
        void MapDesktopSurface();
        void UnMapDesktopSurface();
        [PreserveSig] int ReleaseFrame();
    }

    [ComImport]
    [Guid("035f3ab4-482e-4e50-b41f-8a7f8bd8960b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIResource
    {
        void SetPrivateData();
        void SetPrivateDataInterface();
        void GetPrivateData();
        void GetParent();
        void GetDevice();
        void GetSharedHandle();
        void GetUsage();
        void SetEvictionPriority();
        void GetEvictionPriority();
    }
}
