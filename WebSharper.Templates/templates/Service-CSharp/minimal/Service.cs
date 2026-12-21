using WebSharper;
using WebSharper.Sitelets;

public class Service
{
    [EndPoint("/")]
    public record Home;

    [Website]
    public static Sitelet<object> Main =>
        new SiteletBuilder()
            .With<Home>((ctx, _) => Content.Text("Service version 1.0"))
            .Install();
}
