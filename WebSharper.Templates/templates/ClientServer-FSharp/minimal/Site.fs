namespace WebSharper.ClientServer.FSharp

open WebSharper
open WebSharper.Sitelets
open WebSharper.UI
open WebSharper.UI.Html
open WebSharper.UI.Server

type EndPoint =
    | [<EndPoint "/">] Home

module Site =

    open type WebSharper.UI.ClientServer

    let HomePage (ctx: Context<EndPoint>) =
        Content.Page(
            Templates.MainTemplate()
                .Title("Home")
                .Body([ div [] [client (Client.Main())] ])
                .Doc(),
            Bundle = "home"
        )

    [<Website>]
    let Main =
        Application.MultiPage (fun ctx endpoint ->
            match endpoint with
            | EndPoint.Home -> HomePage ctx
        )
