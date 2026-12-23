module Service

open WebSharper
open WebSharper.Sitelets

type EndPoint =
    | [<EndPoint "/">] Home

[<Website>]
let Main =
    Application.MultiPage (fun ctx endpoint ->
        match endpoint with
        | Home -> Content.Text "Service version 1.0"
    )
