using System.Runtime.InteropServices.JavaScript;
using NetWasm.UI.Browser;
using NetWasm.UI.Routing;

namespace Examples;

public static partial class Program
{
    [JSExport("start")]
    public static void Start()
    {
        // The router reads the base path from <base href>. After a navigation the example's heading has the focus and its
        // title is read out, as after a full page load.
        BrowserApp.Start(new AppRoot(), new RouterOptions { Focus = true, FocusTarget = ".examples-main h1", Announce = true });
    }
}
