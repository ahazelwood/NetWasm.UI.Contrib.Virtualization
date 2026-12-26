using System;
using System.Threading;
using System.Threading.Tasks;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace Examples.Demos;

/// <summary>Helpers the demos share.</summary>
internal static class Demo
{
    /// <summary>A network round trip that takes <paramref name="milliseconds"/>, on the app's timer.</summary>
    public static Task Delay(int milliseconds, CancellationToken cancellation)
    {
        var done = new TaskCompletionSource<bool>();
        var timer = After(Math.Max(0, milliseconds), () => done.TrySetResult(true));
        cancellation.Register(() =>
        {
            timer.Dispose();
            done.TrySetCanceled();
        });
        return done.Task;
    }

    public static VirtualAnchorMode Mode(string value) =>
        value == "Start" ? VirtualAnchorMode.Start
        : value == "End" ? VirtualAnchorMode.End
        : VirtualAnchorMode.None;

    public static int Number(string text, int fallback) =>
        int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : fallback;
}
