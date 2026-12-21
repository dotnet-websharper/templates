namespace WebSharper.Offline.FSharp

open WebSharper
open WebSharper.Sitelets
open WebSharper.UI
open WebSharper.UI.Html
open WebSharper.UI.Server

type EndPoint =
    | [<EndPoint "GET /">] Home

module Site =

    open type WebSharper.UI.ClientServer

    let HomePage (ctx: Context<EndPoint>) =
        Content.Page(
            Templates.MainTemplate()
                .Title("Home")
                .Body([ div [] [client (Client.Main())] ])
                .Doc()
        )

    [<Website>]
    let Main =
        Application.MultiPage (fun ctx endpoint ->
            match endpoint with
            | Home -> HomePage ctx
        )

[<Sealed>]
type Website() =
    interface IWebsite<EndPoint> with
        member this.Sitelet = Site.Main
        member this.Actions = [Home]

[<assembly: Website(typeof<Website>)>]
do ()
