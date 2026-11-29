using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

internal sealed class DirectHidController {
    private const ushort SonyVendorId = 0x054C;
    private const ushort DualSenseProductId = 0x0CE6;
    private const ushort DualSenseEdgeProductId = 0x0DF2;
    private const int HidpStatusSuccess = 0x110000;
    internal const int UsbInputReportLength = 64;
    private const int TouchpadMaxX = 1919;
    private const int TouchpadMaxY = 1079;
    private const int TouchpadEdgeTolerance = 128;
    // USB input normally arrives far more often. A stalled read must not keep
    // replaying its last stick direction indefinitely; this is a failsafe,
    // not an additional filtering delay on fresh reports.
    internal const int ReportTimeoutMilliseconds = 250;
    internal static readonly long ReportTimeoutTicks = Stopwatch.Frequency * ReportTimeoutMilliseconds / 1000;
    private static readonly ControllerState DisconnectedState = new ControllerState();

    public volatile ControllerState State = new ControllerState();

    private Thread _thread;
    private readonly object _lifecycleLock = new object();
    private readonly Func<Stream> _openDevice;
    private CancellationTokenSource _stopSignal;
    private string _deviceName = "DualSense";
    private string _inputDevicePath;
    private long _lastHidErrorLogMs = -10000;
    private long _reportSequence;

    public DirectHidController() : this(null) { }

    internal DirectHidController(Func<Stream> openDevice) {
        _openDevice = openDevice ?? FindAndOpenDevice;
        _deviceName = "DualSense / Direct HID (USB)";
    }

    public string DisplayName {
        get { return _deviceName; }
    }

    internal ControllerState GetCurrentState(long nowTicks) {
        ControllerState snapshot = State;
        return HasTimedOut(snapshot, nowTicks) ? DisconnectedState : snapshot;
    }

    private static bool HasTimedOut(ControllerState snapshot, long nowTicks) {
        return snapshot.Connected && snapshot.ReportReceivedTicks > 0 &&
            nowTicks - snapshot.ReportReceivedTicks >= ReportTimeoutTicks;
    }

    private void PublishDisconnected() {
        ControllerState previous = State;
        if (previous.Connected) State = new ControllerState { InputGeneration = previous.InputGeneration + 1 };
    }

    public void Start() {
        lock (_lifecycleLock) {
            if (_thread != null && _thread.IsAlive) return;
            _stopSignal = new CancellationTokenSource();
            CancellationTokenSource stopSignal = _stopSignal;
            _thread = new Thread(() => {
                try {
                    Loop(stopSignal.Token);
                } finally {
                    PublishDisconnected();
                    lock (_lifecycleLock) {
                        _stopSignal = null;
                        stopSignal.Dispose();
                    }
                }
            });
            _thread.IsBackground = true;
            _thread.Priority = ThreadPriority.AboveNormal;
            _thread.Start();
        }
    }

    public void Stop() {
        Thread thread;
        lock (_lifecycleLock) {
            if (_stopSignal != null) _stopSignal.Cancel();
            thread = _thread;
        }
        if (thread != null && thread != Thread.CurrentThread && !thread.Join(1000)) {
            LogHidError("正在等待 HID 读取取消；设备句柄将由读取线程释放。");
        }
    }

    private void Loop(CancellationToken cancellationToken) {
        byte[] buffer = new byte[UsbInputReportLength];
        while (!cancellationToken.IsCancellationRequested) {
            try {
                // Only this thread owns/disposes the stream. ReadAsync cancels the
                // outstanding OS read before disposal, without closing a shared handle.
                _inputDevicePath = null;
                using (Stream device = _openDevice()) {
                    if (device != null) {
                        while (!cancellationToken.IsCancellationRequested) {
                            int bytesRead = device.ReadAsync(buffer.AsMemory(), cancellationToken).AsTask().GetAwaiter().GetResult();
                            if (bytesRead == 0) break;
                            if (cancellationToken.IsCancellationRequested) break;
                            ParseReport(buffer.AsSpan(0, bytesRead));
                        }
                    }
                }
            } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
                break;
            } catch (Exception ex) {
                LogHidError("HID 读取失败：" + ex.GetType().Name + "：" + ex.Message);
            } finally {
                PublishDisconnected();
            }
            // Publish disconnection before retrying so held outputs can be released.
            if (cancellationToken.WaitHandle.WaitOne(1000)) break;
        }
    }

    private Stream FindAndOpenDevice() {
        Guid hidGuid;
        NativeMethods.HidD_GetHidGuid(out hidGuid);

        IntPtr deviceInfoSet = NativeMethods.SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero, 0x12);
        if (deviceInfoSet == new IntPtr(-1)) return null;

        NativeMethods.SP_DEVICE_INTERFACE_DATA interfaceData = new NativeMethods.SP_DEVICE_INTERFACE_DATA();
        interfaceData.cbSize = (uint)Marshal.SizeOf(interfaceData);

        uint index = 0;

        try {
            while (NativeMethods.SetupDiEnumDeviceInterfaces(deviceInfoSet, IntPtr.Zero, ref hidGuid, index, ref interfaceData)) {
                index++;
                uint requiredSize = 0;
                NativeMethods.SetupDiGetDeviceInterfaceDetail(deviceInfoSet, ref interfaceData, IntPtr.Zero, 0, out requiredSize, IntPtr.Zero);
                if (requiredSize == 0) continue;

                IntPtr detailData = Marshal.AllocHGlobal((int)requiredSize);
                try {
                    Marshal.WriteInt32(detailData, (IntPtr.Size == 8) ? 8 : (Marshal.SystemDefaultCharSize == 1 ? 5 : 6));
                    if (!NativeMethods.SetupDiGetDeviceInterfaceDetail(deviceInfoSet, ref interfaceData, detailData, requiredSize, out requiredSize, IntPtr.Zero)) {
                        continue;
                    }

                    string devicePath = Marshal.PtrToStringAuto(new IntPtr(detailData.ToInt64() + 4));
                    if (!IsDualSenseUsbPath(devicePath)) continue;

                    const uint FileFlagOverlapped = 0x40000000;
                    IntPtr handle = NativeMethods.CreateFile(devicePath, 0x80000000, 3, IntPtr.Zero, 3, FileFlagOverlapped, IntPtr.Zero);
                    if (handle == new IntPtr(-1)) continue;

                    SafeFileHandle safeHandle = new SafeFileHandle(handle, true);
                    bool keepHandle = false;
                    try {
                        NativeMethods.HIDD_ATTRIBUTES attrs = new NativeMethods.HIDD_ATTRIBUTES();
                        attrs.Size = (uint)Marshal.SizeOf(attrs);
                        if (!NativeMethods.HidD_GetAttributes(handle, ref attrs)) continue;
                        if (!IsDualSenseProduct(attrs.VendorID, attrs.ProductID)) continue;

                        if (!IsGamepadCollection(handle)) continue;

                        // Disable FileStream buffering: one completed read remains one HID report.
                        FileStream device = new FileStream(safeHandle, FileAccess.Read, 1, true);
                        _deviceName = ProductName(attrs.ProductID);
                        _inputDevicePath = devicePath;
                        keepHandle = true;
                        return device;
                    } finally {
                        if (!keepHandle) safeHandle.Dispose();
                    }
                } finally {
                    Marshal.FreeHGlobal(detailData);
                }
            }
        } finally {
            NativeMethods.SetupDiDestroyDeviceInfoList(deviceInfoSet);
        }
        return null;
    }

    private static bool IsDualSenseProduct(ushort vendorId, ushort productId) {
        return vendorId == SonyVendorId &&
               (productId == DualSenseProductId || productId == DualSenseEdgeProductId);
    }

    private static bool IsDualSenseUsbPath(string devicePath) {
        if (String.IsNullOrEmpty(devicePath)) return false;
        string path = devicePath.ToLowerInvariant();
        return path.Contains("vid_054c") &&
               (path.Contains("pid_0ce6") || path.Contains("pid_0df2"));
    }

    private static bool IsGamepadCollection(IntPtr handle) {
        IntPtr preparsedData;
        if (!NativeMethods.HidD_GetPreparsedData(handle, out preparsedData)) return false;
        try {
            NativeMethods.HIDP_CAPS caps;
            if (NativeMethods.HidP_GetCaps(preparsedData, out caps) != HidpStatusSuccess) return false;
            if (caps.UsagePage != 1 || (caps.Usage != 4 && caps.Usage != 5)) return false;
            // This reader supports the USB collection's fixed-size reports only.
            return caps.InputReportByteLength == UsbInputReportLength;
        } finally {
            NativeMethods.HidD_FreePreparsedData(preparsedData);
        }
    }

    private static string ProductName(ushort productId) {
        string name = productId == DualSenseEdgeProductId ? "DualSense Edge" : "DualSense";
        return name + " (PID 0x" + productId.ToString("X4", CultureInfo.InvariantCulture) + ")";
    }

    private bool ParseReport(ReadOnlySpan<byte> r) {
        ControllerState s;
        if (!TryParseDualSenseReportSpan(r, out s)) {
            // Rejecting the report must also invalidate the old input. Leaving
            // State intact here would continue moving from its previous value.
            PublishDisconnected();
            InputDiagnostics.RecordInvalidReport(r, _inputDevicePath);
            LogHidError("忽略了无法解析的 DualSense HID 报告（长度 " + r.Length + "）。");
            return false;
        }
        s.ReportReceivedTicks = Stopwatch.GetTimestamp();
        ControllerState previous = State;
        // Carry the boundary with the next valid report even if the mapper
        // never sampled the intervening invalid or expired state.
        s.InputGeneration = previous.InputGeneration + (HasTimedOut(previous, s.ReportReceivedTicks) ? 1 : 0);
        s.ReportSequence = Interlocked.Increment(ref _reportSequence);
        s.InputDevicePath = _inputDevicePath;
        InputDiagnostics.RecordReport(s, r);
        State = s;
        return true;
    }

    private void LogHidError(string message) {
        long now = Environment.TickCount64;
        if (now - Interlocked.Read(ref _lastHidErrorLogMs) < 1000) return;
        Interlocked.Exchange(ref _lastHidErrorLogMs, now);
        try { Console.Error.WriteLine("[warn] " + message); } catch { }
    }

    internal static bool TryParseDualSenseReport(byte[] r, out ControllerState s) {
        return TryParseDualSenseReportSpan(r, out s);
    }

    internal static bool TryParseDualSenseReportSpan(ReadOnlySpan<byte> r, out ControllerState s) {
        s = null;
        // The project supports wired USB DualSense only. Report ID 0x01 also
        // exists in Bluetooth compact mode with different button offsets; a
        // short or padded report must not silently select another layout.
        if (r.Length != UsbInputReportLength || r[0] != 0x01) return false;
        return TryParseDualSenseFullReport(r, out s);
    }

    private static bool TryParseDualSenseFullReport(ReadOnlySpan<byte> r, out ControllerState s) {
        const int offset = 1;
        s = new ControllerState {
            Connected = true,
            InputReportLength = r.Length,
            InputReportId = r[0],
            HardwareSequence = r[7],
            RawLX = r[1], RawLY = r[2], RawRX = r[3], RawRY = r[4],
            RawL2 = r[5], RawR2 = r[6],
            RawButtons0 = r[8], RawButtons1 = r[9],
            RawButtons2 = r[10], RawButtons3 = r[11]
        };
        s.LX = Axis(r[offset + 0]);
        s.LY = Axis(r[offset + 1]);
        s.RX = Axis(r[offset + 2]);
        s.RY = Axis(r[offset + 3]);
        s.L2 = Trigger(r[offset + 4]);
        s.R2 = Trigger(r[offset + 5]);

        FillDpadAndFace(s, r[offset + 7]);
        FillShoulderAndSystemButtons(s, r[offset + 8], r[offset + 9]);

        // USB has one documented touch layout. An invalid contact must not
        // make sensor/adjacent bytes become a second guessed touch report.
        TryParseTouchPoints(s, r, offset + 32);
        return true;
    }

    private static void FillShoulderAndSystemButtons(ControllerState s, byte buttons1, byte buttons2) {
        s.L1 = (buttons1 & 0x01) != 0;
        s.R1 = (buttons1 & 0x02) != 0;
        s.L2 = Math.Max(s.L2, (buttons1 & 0x04) != 0 ? 1.0 : 0.0);
        s.R2 = Math.Max(s.R2, (buttons1 & 0x08) != 0 ? 1.0 : 0.0);
        s.Create = (buttons1 & 0x10) != 0;
        s.Options = (buttons1 & 0x20) != 0;
        s.L3 = (buttons1 & 0x40) != 0;
        s.R3 = (buttons1 & 0x80) != 0;

        s.Home = (buttons2 & 0x01) != 0;
        s.TouchClick = (buttons2 & 0x02) != 0;
        s.Mute = (buttons2 & 0x04) != 0;
    }

    private static bool TryParseTouchPoints(ControllerState s, ReadOnlySpan<byte> r, int offset) {
        TouchPoint p1;
        TouchPoint p2;
        if (!TryReadTouchPair(r, offset, out p1, out p2)) return false;
        AssignTouchPoints(s, p1, p2);
        return true;
    }

    private static bool TryReadTouchPair(ReadOnlySpan<byte> r, int offset, out TouchPoint p1, out TouchPoint p2) {
        p1 = new TouchPoint();
        p2 = new TouchPoint();
        if (!TryReadTouchPoint(r, offset, out p1)) return false;
        if (!TryReadTouchPoint(r, offset + 4, out p2)) return false;
        return true;
    }

    private static int ActiveTouchCount(TouchPoint p1, TouchPoint p2) {
        return (p1.Active ? 1 : 0) + (p2.Active ? 1 : 0);
    }

    private static void AssignTouchPoints(ControllerState s, TouchPoint p1, TouchPoint p2) {
        s.Touch1Active = p1.Active;
        s.Touch1Id = p1.Id;
        s.Touch1X = p1.X;
        s.Touch1Y = p1.Y;
        s.Touch2Active = p2.Active;
        s.Touch2Id = p2.Id;
        s.Touch2X = p2.X;
        s.Touch2Y = p2.Y;
        s.TouchCount = ActiveTouchCount(p1, p2);
    }

    private static bool TryReadTouchPoint(ReadOnlySpan<byte> r, int offset, out TouchPoint point) {
        point = new TouchPoint();
        if (offset < 0 || r.Length <= offset + 3) return false;
        point.Active = (r[offset] & 0x80) == 0;
        point.Id = r[offset] & 0x7F;
        point.X = r[offset + 1] | ((r[offset + 2] & 0x0F) << 8);
        point.Y = ((r[offset + 2] >> 4) & 0x0F) | (r[offset + 3] << 4);
        if (point.Active && !TryNormalizeTouchPointBounds(ref point)) return false;
        return true;
    }

    private static bool TryNormalizeTouchPointBounds(ref TouchPoint point) {
        if (point.X <= TouchpadMaxX && point.Y <= TouchpadMaxY) return true;

        if (point.X <= TouchpadMaxX + TouchpadEdgeTolerance &&
            point.Y <= TouchpadMaxY + TouchpadEdgeTolerance) {
            point.Active = false;
            return true;
        }

        return false;
    }

    private struct TouchPoint {
        public bool Active;
        public int Id;
        public int X;
        public int Y;
    }

    private static void FillDpadAndFace(ControllerState s, byte b) {
        int d = b & 0x0F;
        s.Up = d == 0 || d == 1 || d == 7;
        s.Right = d == 1 || d == 2 || d == 3;
        s.Down = d == 3 || d == 4 || d == 5;
        s.Left = d == 5 || d == 6 || d == 7;
        s.Square = (b & 0x10) != 0;
        s.Cross = (b & 0x20) != 0;
        s.Circle = (b & 0x40) != 0;
        s.Triangle = (b & 0x80) != 0;
    }

    private static double Axis(byte value) {
        return Clamp(((double)value - 127.5) / 127.5, -1.0, 1.0);
    }

    private static double Trigger(byte value) {
        return Clamp((double)value / 255.0, 0.0, 1.0);
    }

    private static double Clamp(double value, double min, double max) {
        return value < min ? min : (value > max ? max : value);
    }
}
