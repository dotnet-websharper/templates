using System.Collections.Generic;
using WebSharper;
using WebSharper.Sitelets;
using WebSharper.UI;
using static WebSharper.UI.Html;

[assembly: Website(typeof(WebSharper.Offline.CSharp.Website))]

namespace WebSharper.Offline.CSharp;

[EndPoint("/")]
public record Home;

class Website : IWebsite<object>
{
    public IEnumerable<object> Actions =>
        new object[] { new Home() };

    public Sitelet<object> Sitelet =>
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
