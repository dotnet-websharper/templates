namespace WebSharper.ClientServer.FSharp

open WebSharper
open WebSharper.UI
open WebSharper.UI.Templating

[<JavaScript>]
module Templates =

    type MainTemplate = Templating.Template<"Main.html", ClientLoad.FromDocument, ServerLoad.WhenChanged>

[<JavaScript>]
module Client =

    // The client-side content of the home page
    let Main () =
        Doc.Empty
