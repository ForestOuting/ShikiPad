using System;
using System.Threading;

internal sealed class InputPermissionException : InvalidOperationException {
    private static int _noticeShown;

    public InputPermissionException() : base("由于没有安装驱动，无法在权限窗口用手柄进行操作；如果有需要，可以更换带驱动的有权限版本") { }

    public void ShowNoticeOnce() {
        if (Interlocked.Exchange(ref _noticeShown, 1) == 0) Console.WriteLine(Message);
    }
}
