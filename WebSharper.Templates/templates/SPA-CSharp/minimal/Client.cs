using WebSharper;
using WebSharper.UI;
using WebSharper.UI.Client;

namespace WebSharper.SPA.CSharp;

[JavaScript]
public class App
{
    [SPAEntryPoint]
    public static void ClientMain()
    {
        new Template.Index.Main()
            .Doc()
            .RunById("main");
    }
}
