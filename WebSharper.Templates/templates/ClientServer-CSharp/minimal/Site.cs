using WebSharper;
using WebSharper.Sitelets;
using WebSharper.UI;
using static WebSharper.UI.Html;

namespace WebSharper.ClientServer.CSharp;

public class Site
{
    [EndPoint("/")]
    public record Home;

    [Website]
    public static Sitelet<object> Main =>
        new SiteletBuilder()
            .With<Home>((ctx, action) =>
                Content.Page(
                    new Template.Main()
                        .Title("Home")
                        .Body(div(client(() => Client.ClientMain())))
                        .Doc(),
                    Bundle: "home"
                )
            )
            .Install();
}
