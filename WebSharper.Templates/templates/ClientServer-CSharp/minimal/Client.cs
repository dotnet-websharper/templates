using WebSharper;
using WebSharper.UI;

namespace WebSharper.ClientServer.CSharp;

[JavaScript]
public static class Client
{
    // The client-side content of the home page
    static public IControlBody ClientMain()
    {
        return Doc.Empty;
    }
}
