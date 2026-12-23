// Tests a WebSharper.Templates package end to end: instantiates every template with
// `dotnet new`, builds them in one solution in Release, then starts the web projects
// and checks that they serve their pages and the scripts those pages reference.
//
// Usage: dotnet fsi test-templates.fsx <WebSharper.Templates nupkg> <work folder>
//            [--typescript-mode JavaScript|JavaScriptWithDefinitions|TypeScript] [--typescript] [--no-sample]
//
// --typescript-mode is passed to the templates that have that mode (the default is the default of
// each template); --typescript is short for --typescript-mode TypeScript.
// In TypeScript mode, the projects type-check their generated .ts files in the build. Tests that they did, and that a wrong inline fails the build. In JavaScript mode, no .d.ts file may be generated.
// With --no-sample, the templates are created without their sample code (--include-sample false),
// and only the pages that are there without it are checked.
// At the end, all projects are cleaned: only the files that the template created may stay.
//
// The work folder is deleted and recreated. The package is installed into a custom
// template hive inside it, so templates installed for the user are left untouched.
// The folder of the package is added as a NuGet source, so WebSharper packages built
// locally next to it (WSPackageFolder) are found too.

open System
open System.Collections.Concurrent
open System.Diagnostics
open System.IO
open System.IO.Compression
open System.Net
open System.Net.Http
open System.Net.Sockets
open System.Text.RegularExpressions
open System.Threading

let usage =
    "Usage: dotnet fsi test-templates.fsx <WebSharper.Templates nupkg> <work folder> " +
    "[--typescript-mode JavaScript|JavaScriptWithDefinitions|TypeScript] [--typescript] [--no-sample]"

let typeScriptModes = [ "JavaScript"; "JavaScriptWithDefinitions"; "TypeScript" ]

/// Positional arguments, the TypeScript mode given (if any) and whether the sample code is included.
let positional, typeScriptMode, includeSample =
    let rec parse args (pos, mode, sample) =
        match args with
        | [] -> List.rev pos, mode, sample
        | "--typescript" :: rest -> parse rest (pos, Some "TypeScript", sample)
        | "--typescript-mode" :: m :: rest ->
            match typeScriptModes |> List.tryFind (fun x -> String.Equals(x, m, StringComparison.OrdinalIgnoreCase)) with
            | Some m -> parse rest (pos, Some m, sample)
            | None -> failwithf "Unknown TypeScript mode: %s\n%s" m usage
        | "--no-sample" :: rest -> parse rest (pos, mode, false)
        | a :: _ when a.StartsWith "--" -> failwithf "Unknown option: %s\n%s" a usage
        | a :: rest -> parse rest (a :: pos, mode, sample)
    parse (fsi.CommandLineArgs |> Array.skip 1 |> List.ofArray) ([], None, true)

/// The mode the projects are created with, the default of most templates if not given.
let effectiveMode = typeScriptMode |> Option.defaultValue "JavaScriptWithDefinitions"
let typeScript = effectiveMode = "TypeScript"

let nupkg, workDir =
    match positional with
    | [ nupkg; workDir ] -> Path.GetFullPath nupkg, Path.GetFullPath workDir
    | _ -> failwith usage

if not (File.Exists nupkg) then
    failwithf "Template package not found: %s" nupkg

// Child processes use the same dotnet that runs this script.
let dotnet = Process.GetCurrentProcess().MainModule.FileName
let hive = Path.Combine(workDir, ".hive")

type Check =
    /// Building is the whole test (libraries, extensions, proxies).
    | BuildOnly
    /// Run the project, GET each path and check that the response contains the given text.
    | Site of (string * string) list
    /// Check the static HTML output folder and the local scripts its pages reference.
    | StaticHtml of outputDir: string
    /// Check the generated npm package: entry point, type declarations and source maps.
    | NpmPackage of outputDir: string

type TemplateTest =
    {
        ShortName: string
        Lang: string
        Name: string
        Check: Check
    }

let tests =
    [
        { ShortName = "websharper-lib"; Lang = "F#"; Name = "Fs.Lib"; Check = BuildOnly }
        { ShortName = "websharper-lib"; Lang = "C#"; Name = "Cs.Lib"; Check = BuildOnly }
        { ShortName = "websharper-npm"; Lang = "F#"; Name = "Fs.Npm"; Check = NpmPackage "dist" }
        { ShortName = "websharper-ext"; Lang = "F#"; Name = "Fs.Ext"; Check = BuildOnly }
        { ShortName = "websharper-prx"; Lang = "F#"; Name = "Fs.Prx"; Check = BuildOnly }
        { ShortName = "websharper-prx"; Lang = "C#"; Name = "Cs.Prx"; Check = BuildOnly }
        { ShortName = "websharper-web"; Lang = "F#"; Name = "Fs.Web"; Check = Site [ "/", "<html"; "/about", "<html" ] }
        { ShortName = "websharper-web"; Lang = "C#"; Name = "Cs.Web"; Check = Site [ "/", "<html"; "/about", "<html" ] }
        { ShortName = "websharper-spa"; Lang = "F#"; Name = "Fs.Spa"; Check = Site [ "/", "<html" ] }
        { ShortName = "websharper-spa"; Lang = "C#"; Name = "Cs.Spa"; Check = Site [ "/", "<html" ] }
        { ShortName = "websharper-min"; Lang = "F#"; Name = "Fs.Min"; Check = Site [ "/", "Hello World" ] }
        { ShortName = "websharper-min"; Lang = "C#"; Name = "Cs.Min"; Check = Site [ "/", "Hello World" ] }
        { ShortName = "websharper-svc"; Lang = "F#"; Name = "Fs.Svc"; Check = Site [ "/", "Service version 1.0"; "/user/42", "John" ] }
        { ShortName = "websharper-svc"; Lang = "C#"; Name = "Cs.Svc"; Check = Site [ "/", "Service version 1.0"; "/user/42", "John" ] }
        { ShortName = "websharper-html"; Lang = "F#"; Name = "Fs.Html"; Check = StaticHtml "bin/html" }
        { ShortName = "websharper-html"; Lang = "C#"; Name = "Cs.Html"; Check = StaticHtml "bin/html" }
    ]

/// Pages that only the sample code has.
let samplePaths = set [ "/about"; "/user/42" ]

/// Whether a template has a TypeScript mode: extensions and services have no client-side output,
/// and an SPA project does not write declarations.
let hasTypeScriptMode (t: TemplateTest) mode =
    match t.ShortName with
    | "websharper-ext" | "websharper-svc" -> false
    | "websharper-spa" -> mode <> "JavaScriptWithDefinitions"
    | _ -> true

/// Project references added on top of the templates, to also test cross-project compilation.
let references =
    [
        "Fs.Web", [ "Fs.Lib"; "Fs.Ext"; "Cs.Lib" ]
    ]

let projectFile (name: string) =
    let dir = Path.Combine(workDir, name)
    Directory.GetFiles(dir, name + ".*proj") |> Array.exactlyOne

let run (dir: string) (arguments: string list) =
    printfn "> dotnet %s" (String.Join(" ", arguments))
    let psi = ProcessStartInfo(dotnet, WorkingDirectory = dir, UseShellExecute = false)
    for a in arguments do psi.ArgumentList.Add a
    use proc = Process.Start psi
    proc.WaitForExit()
    if proc.ExitCode <> 0 then
        failwithf "'dotnet %s' failed in %s (exit code %d)" (String.Join(" ", arguments)) dir proc.ExitCode

let http = new HttpClient(Timeout = TimeSpan.FromSeconds 30.)

let tryGet (url: string) =
    try
        use resp = http.GetAsync(url).Result
        Ok (int resp.StatusCode, resp.Content.ReadAsStringAsync().Result)
    with e ->
        Error e.InnerException

let get (url: string) =
    match tryGet url with
    | Ok (status, body) when status >= 200 && status < 300 -> body
    | Ok (status, _) -> failwithf "GET %s returned status %d" url status
    | Error e -> failwithf "GET %s failed: %s" url e.Message

let scriptRegex = Regex("""<script[^>]*\ssrc\s*=\s*["']([^"']+)["']""", RegexOptions.IgnoreCase)
let styleRegex = Regex("""<link[^>]*\shref\s*=\s*["']([^"']+\.css)(?:[?#][^"']*)?["']""", RegexOptions.IgnoreCase)

let localUrls (regex: Regex) (html: string) =
    [ for m in regex.Matches html do
        let src = m.Groups[1].Value
        if not (Regex.IsMatch(src, "^([a-z]+:|//|#)", RegexOptions.IgnoreCase)) then
            yield src.Split('?', '#')[0] ]
    |> List.distinct

/// Local scripts referenced by a page, these must exist.
let localScripts html = localUrls scriptRegex html

/// Local stylesheets referenced by a page. Pages link the bundle's stylesheet even when the
/// bundle has no CSS, so a missing one is only reported.
let localStyles html = localUrls styleRegex html

let bundleCallRegex = Regex("""\bwsbundle\.([\w$]+)""")

/// Checks that what a page calls on its bundle is exported by the scripts of the page.
let checkBundleCalls (name: string) (page: string) (html: string) (scripts: string list) =
    let calls = [ for m in bundleCallRegex.Matches html -> m.Groups[1].Value ] |> List.distinct
    for call in calls do
        // esbuild writes the exports of a bundle as {name:()=>value}
        let export = Regex("(?<![\\w$])" + Regex.Escape call + "\\s*:\\s*\\(\\)\\s*=>")
        if not (scripts |> List.exists export.IsMatch) then
            failwithf "%s: %s calls wsbundle.%s, which is not exported by its scripts" name page call

let freePort () =
    let listener = new TcpListener(IPAddress.Loopback, 0)
    listener.Start()
    let port = (listener.LocalEndpoint :?> IPEndPoint).Port
    listener.Stop()
    port

let testSite (t: TemplateTest) (checks: (string * string) list) =
    let projDir = Path.Combine(workDir, t.Name)
    let dll =
        Directory.GetFiles(Path.Combine(projDir, "bin", "Release"), t.Name + ".dll", SearchOption.AllDirectories)
        |> Array.head
    let baseUrl = sprintf "http://127.0.0.1:%d" (freePort ())
    let psi =
        ProcessStartInfo(dotnet, WorkingDirectory = projDir, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true)
    for a in [ dll; "--urls"; baseUrl ] do psi.ArgumentList.Add a
    let output = ConcurrentQueue<string>()
    use proc = new Process(StartInfo = psi)
    proc.OutputDataReceived.Add(fun e -> if not (isNull e.Data) then output.Enqueue e.Data)
    proc.ErrorDataReceived.Add(fun e -> if not (isNull e.Data) then output.Enqueue e.Data)
    proc.Start() |> ignore
    proc.BeginOutputReadLine()
    proc.BeginErrorReadLine()
    let fail msg =
        failwithf "%s: %s\nServer output:\n%s" t.Name msg (String.Join("\n", output))
    try
        // wait until the server answers
        let deadline = DateTime.Now.AddSeconds 60.
        let rec waitForStart () =
            if proc.HasExited then fail (sprintf "server exited with code %d" proc.ExitCode)
            match tryGet (baseUrl + "/") with
            | Ok _ -> ()
            | Error _ when DateTime.Now < deadline -> Thread.Sleep 500; waitForStart ()
            | Error e -> fail ("server did not start: " + e.Message)
        waitForStart ()
        for path, expected in checks |> List.filter (fun (path, _) -> includeSample || not (samplePaths.Contains path)) do
            let body = try get (baseUrl + path) with e -> fail e.Message
            if not (body.Contains expected) then
                fail (sprintf "GET %s does not contain '%s'" path expected)
            let assetUrl (asset: string) =
                if asset.StartsWith "/" then baseUrl + asset
                else Uri(Uri(baseUrl + path), asset).ToString()
            let scripts =
                [
                    for script in localScripts body do
                        let url = assetUrl script
                        yield (try get url with e -> fail e.Message)
                        printfn "  %s%s -> %s ok" t.Name path url
                ]
            checkBundleCalls t.Name path body scripts
            for style in localStyles body do
                match tryGet (assetUrl style) with
                | Ok (status, _) when status >= 200 && status < 300 -> ()
                | Ok (status, _) -> printfn "  warning: %s%s -> %s returned status %d" t.Name path style status
                | Error e -> printfn "  warning: %s%s -> %s failed: %s" t.Name path style e.Message
        printfn "%s: site ok" t.Name
    finally
        if not proc.HasExited then
            proc.Kill true
            proc.WaitForExit()

let testStaticHtml (t: TemplateTest) (outputDir: string) =
    let dir = Path.Combine(workDir, t.Name, outputDir)
    let pages =
        if Directory.Exists dir then Directory.GetFiles(dir, "*.html", SearchOption.AllDirectories) else [||]
    if Array.isEmpty pages then
        failwithf "%s: no HTML pages generated in %s" t.Name dir
    for page in pages do
        let html = File.ReadAllText page
        let assetPath (asset: string) =
            if asset.StartsWith "/" then Path.Combine(dir, asset.TrimStart '/')
            else Path.Combine(Path.GetDirectoryName page, asset)
        for script in localScripts html do
            if not (File.Exists (assetPath script)) then
                failwithf "%s: %s references missing script %s" t.Name page script
        checkBundleCalls t.Name page html [ for script in localScripts html -> File.ReadAllText (assetPath script) ]
        for style in localStyles html do
            if not (File.Exists (assetPath style)) then
                printfn "  warning: %s: %s references missing stylesheet %s" t.Name page style
    printfn "%s: %d static pages ok" t.Name pages.Length

let testNpmPackage (t: TemplateTest) (outputDir: string) =
    let dir = Path.Combine(workDir, t.Name, outputDir)
    let require (file: string) =
        let path = Path.Combine(dir, file)
        if not (File.Exists path) then
            failwithf "%s: missing npm output %s" t.Name path
    // with TypeScript output, the .ts modules take the place of the .d.ts declarations
    let types =
        match effectiveMode with
        | "TypeScript" -> Some "index.ts"
        | "JavaScriptWithDefinitions" -> Some "index.d.ts"
        | _ -> None
    require "package.json"
    require "index.js"
    types |> Option.iter require
    // package.json points to the types of the mode
    let packageJson = File.ReadAllText(Path.Combine(dir, "package.json"))
    match types with
    | Some types when not (packageJson.Contains(sprintf "\"types\": \"%s\"" types)) ->
        failwithf "%s: package.json does not point to %s" t.Name types
    | None when packageJson.Contains "\"types\"" ->
        failwithf "%s: package.json has types without TypeScript output" t.Name
    | _ -> ()
    let maps = Directory.GetFiles(dir, "*.js.map", SearchOption.AllDirectories)
    if Array.isEmpty maps then
        failwithf "%s: no source maps generated in %s" t.Name dir
    // A build without changes must keep the output. Packages packed on this computer less than some hours ago can be newer
    // than the output of the first build (zip files have local times), which would compile again: prevent that.
    for file in Directory.GetFiles(Path.Combine(workDir, t.Name, "obj"), "*", SearchOption.AllDirectories) do
        File.SetLastWriteTimeUtc(file, File.GetLastWriteTimeUtc(file).AddDays 1.)
    run workDir [ "build"; projectFile t.Name; "-c"; "Release"; "-nr:false" ]
    require "package.json"
    require "index.js"
    printfn "%s: npm package ok (index.js, %s, %d source maps)" t.Name (defaultArg types "no types") maps.Length

/// The folder that the pages of a bundled project are served from, and the folder of its scripts in that.
let bundledOutput (t: TemplateTest) =
    match t.ShortName with
    | "websharper-web" | "websharper-min" -> Some ("wwwroot", "Scripts/WebSharper")
    | "websharper-spa" -> Some ("wwwroot", "Scripts")
    | "websharper-html" -> Some ("bin/html", "Scripts/WebSharper")
    | _ -> None

/// Checks that only the final bundles are in the scripts folder, not the generated code that they are made from.
let checkOnlyBundles (t: TemplateTest) (root: string) (scripts: string) =
    let dir = Path.Combine(root, scripts)
    let files = if Directory.Exists dir then Directory.GetFiles(dir, "*", SearchOption.AllDirectories) else [||]
    let isBundle (file: string) =
        Path.GetFullPath(Path.GetDirectoryName file) = Path.GetFullPath dir
        && (file.EndsWith ".js" || file.EndsWith ".css")
        && not (Regex.IsMatch(File.ReadAllText file, "^(import|export)\\b", RegexOptions.Multiline))
    let others = files |> Array.filter (isBundle >> not)
    if not (Array.isEmpty others) then
        failwithf "%s: %d files other than the bundles in %s: %s" t.Name others.Length dir
            (String.Join(", ", others |> Array.truncate 5 |> Array.map (fun f -> Path.GetRelativePath(dir, f))))
    printfn "%s: only bundles in %s (%d files)" t.Name dir files.Length
    files |> Array.map (fun f -> Path.GetRelativePath(dir, f)) |> Array.sort

/// Debug builds write the generated code to wwwroot, publishing in Release after that must not keep or publish it.
let testPublishAfterDebug (name: string) =
    let t = tests |> List.find (fun t -> t.Name = name)
    let root, scripts = (bundledOutput t).Value
    let root = Path.Combine(workDir, name, root)
    let publishDir = Path.Combine(workDir, "publish", name)
    run workDir [ "build"; projectFile name; "-c"; "Debug"; "-nr:false" ]
    if Directory.GetFiles(Path.Combine(root, scripts), "Runtime.js", SearchOption.AllDirectories) |> Array.isEmpty then
        failwithf "%s: the Debug build did not write its modules to %s" name root
    run workDir [ "publish"; projectFile name; "-c"; "Release"; "-nr:false"; "-o"; publishDir ]
    let built = checkOnlyBundles t root scripts
    let published =
        checkOnlyBundles t (Path.Combine(publishDir, "wwwroot")) scripts
    if Array.isEmpty built || built <> published then
        failwithf "%s: bundles built: %A, published: %A" name built published

/// In JavaScript mode, checks that no TypeScript declarations are generated.
let checkNoDeclarations () =
    let files =
        Directory.GetFiles(workDir, "*.d.ts", SearchOption.AllDirectories)
        |> Array.filter (fun f -> not (f.Contains "node_modules"))
    if not (Array.isEmpty files) then
        failwithf "TypeScript declarations generated in JavaScript mode: %s" (String.Join(", ", Array.truncate 5 files))
    printfn "No TypeScript declarations generated in JavaScript mode"

/// Templates that write their client-side output to disk, and type-check it in TypeScript mode.
let hasTypeCheck (t: TemplateTest) =
    match t.ShortName with
    | "websharper-web" | "websharper-spa" | "websharper-html" | "websharper-min" | "websharper-npm" -> true
    | _ -> false

/// The configuration files that the TypeCheck target of a project wrote for tsc, listing the files to check.
let typeCheckConfigs (t: TemplateTest) configuration =
    let obj = Path.Combine(workDir, t.Name, "obj", configuration)
    if Directory.Exists obj then Directory.GetFiles(obj, "*.websharper.tsconfig.json", SearchOption.AllDirectories) else [||]

/// Projects have what the type check needs only in TypeScript mode, and then the build ran it on their output.
let checkTypeCheckRan () =
    for t in tests do
        let expected = typeScript && hasTypeCheck t
        let file name = Path.Combine(workDir, t.Name, name)
        if File.Exists(file "tsconfig.json") <> expected then
            failwithf "%s: %s tsconfig.json in TypeScript mode %s" t.Name (if expected then "no" else "unexpected") effectiveMode
        let hasPackage = File.ReadAllText(projectFile t.Name).Contains "Microsoft.TypeScript.MSBuild"
        if hasPackage <> expected then
            failwithf "%s: %s TypeScript package in TypeScript mode %s" t.Name (if expected then "no" else "unexpected") effectiveMode
        if expected then
            let files = typeCheckConfigs t "Release" |> Array.sumBy (fun f -> Regex.Matches(File.ReadAllText f, "\\.tsx?\"").Count)
            if files = 0 then failwithf "%s: the build did not type-check any .ts file" t.Name
            printfn "%s: %d .ts files type-checked by the build" t.Name files

/// Runs dotnet and returns its exit code and output.
let tryRun (dir: string) (arguments: string list) =
    printfn "> dotnet %s" (String.Join(" ", arguments))
    let psi = ProcessStartInfo(dotnet, WorkingDirectory = dir, UseShellExecute = false, RedirectStandardOutput = true)
    for a in arguments do psi.ArgumentList.Add a
    use proc = Process.Start psi
    let output = proc.StandardOutput.ReadToEnd()
    proc.WaitForExit()
    proc.ExitCode, output

let wrongInlineFSharp = """module WrongInline

open WebSharper
open WebSharper.JavaScript

[<JavaScript; Inline "$x.toUpperCase()">]
let upper (x: int) = X<string>

[<JavaScript>]
let run () = upper 1
"""

let wrongInlineCSharp = """using WebSharper;
using static WebSharper.JavaScript.Interop;

[JavaScript]
public static class WrongInline
{
    [Inline("$x.toUpperCase()")]
    public static string Upper(int x) => X<string>();

    public static string Run() => Upper(1);
}
"""

/// Adds a module with a wrong inline to a project: its Debug build must fail with the type error. Then removes it:
/// the project must build, although the .ts file of the module is still there.
let testWrongInline (name: string) =
    let project = projectFile name
    let original = File.ReadAllText project
    let fsharp = project.EndsWith ".fsproj"
    let source = Path.Combine(workDir, name, if fsharp then "WrongInline.fs" else "WrongInline.cs")
    let build () = tryRun workDir [ "build"; project; "-c"; "Debug"; "-nr:false" ]
    File.WriteAllText(source, if fsharp then wrongInlineFSharp else wrongInlineCSharp)
    if fsharp then
        let i = original.IndexOf "<Compile "
        File.WriteAllText(project, original.Insert(i, "<Compile Include=\"WrongInline.fs\" />\n    "))
    let exitCode, output = build ()
    if exitCode = 0 || not (Regex.IsMatch(output, @"WrongInline\.ts\(\d+,\d+\): error TS\d+: Property 'toUpperCase' does not exist")) then
        failwithf "%s: a wrong inline was not reported as a type error (exit code %d)\n%s" name exitCode output
    File.Delete source
    File.WriteAllText(project, original)
    let exitCode, output = build ()
    if exitCode <> 0 then
        failwithf "%s: the build failed after removing the wrong inline (exit code %d)\n%s" name exitCode output
    let leftover = Directory.GetFiles(Path.Combine(workDir, name, "wwwroot"), "WrongInline.ts", SearchOption.AllDirectories)
    printfn "%s: wrong inline reported by the build, not after removing it (%d leftover .ts file)" name leftover.Length

/// Files of a created project, without the npm packages.
let projectFiles (t: TemplateTest) =
    let dir = Path.Combine(workDir, t.Name)
    Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
    |> Array.map (fun f -> Path.GetRelativePath(dir, f).Replace('\\', '/'))
    |> Array.filter (fun f -> not (f.StartsWith "node_modules/"))
    |> set

/// Cleaning both configurations leaves only the files that the template created, and those of NuGet and npm.
let testClean (solution: string) (created: Map<string, Set<string>>) =
    for configuration in [ "Debug"; "Release" ] do
        run workDir [ "clean"; solution; "-c"; configuration; "-nr:false" ]
    for t in tests do
        let files = projectFiles t
        let isKept (f: string) =
            f = "package-lock.json" || (f.StartsWith "obj/" && not (f.Contains("websharper", StringComparison.OrdinalIgnoreCase)))
        let left = files - created[t.Name] |> Set.filter (isKept >> not) |> List.ofSeq
        if not left.IsEmpty then
            failwithf "%s: clean leaves %d files: %s" t.Name left.Length (String.Join(", ", List.truncate 5 left))
        let deleted = created[t.Name] - files |> List.ofSeq
        if not deleted.IsEmpty then
            failwithf "%s: clean deleted files of the project: %s" t.Name (String.Join(", ", deleted))
        printfn "%s: clean ok" t.Name

/// The F# booster (wsfscservice) keeps running after a build, with its working directory in
/// the first project it compiled, which keeps an earlier work folder locked on Windows. If the
/// folder can't be deleted, stop the boosters of the WebSharper.FSharp versions referenced by
/// the templates. They are left running otherwise: builds after this one in the same stack
/// connect to them, and a booster started from inside some MSBuild builds can hang them.
let boosterVersions =
    use zip = ZipFile.OpenRead nupkg
    zip.Entries
    |> Seq.filter (fun e -> e.FullName.EndsWith ".fsproj")
    |> Seq.collect (fun e ->
        use reader = new StreamReader(e.Open())
        Regex.Matches(reader.ReadToEnd(), """Include="WebSharper\.FSharp"\s+Version="([^"]+)" """.TrimEnd())
        |> Seq.map (fun m -> m.Groups[1].Value.ToLowerInvariant())
        |> List.ofSeq)
    |> Seq.distinct
    |> List.ofSeq

let stopBoosters () =
    let sep = string Path.DirectorySeparatorChar
    for proc in Process.GetProcessesByName "wsfscservice" do
        let path = try proc.MainModule.FileName.ToLowerInvariant() with _ -> ""
        if boosterVersions |> List.exists (fun v -> path.Contains("websharper.fsharp" + sep + v + sep)) then
            printfn "Stopping wsfscservice (PID %d)" proc.Id
            proc.Kill()
            proc.WaitForExit()

if Directory.Exists workDir then
    try
        Directory.Delete(workDir, true)
    with :? IOException | :? UnauthorizedAccessException ->
        stopBoosters ()
        Directory.Delete(workDir, true)
Directory.CreateDirectory workDir |> ignore

let nugetConfig =
    String.concat "\n" [
        """<?xml version="1.0" encoding="utf-8"?>"""
        "<configuration>"
        "  <packageSources>"
        sprintf """    <add key="websharper-local-build" value="%s" />""" (Path.GetDirectoryName nupkg)
        "  </packageSources>"
        "</configuration>"
    ]
File.WriteAllText(Path.Combine(workDir, "NuGet.Config"), nugetConfig)

run workDir [ "new"; "install"; nupkg; "--debug:custom-hive"; hive ]
run workDir [ "new"; "sln"; "-n"; "TemplateTests" ]
let solution = Directory.GetFiles(workDir, "TemplateTests.sln*") |> Array.exactlyOne

/// Template options of the test run.
let templateOptions (t: TemplateTest) =
    [
        match typeScriptMode with
        | Some m when hasTypeScriptMode t m -> yield! [ "--typescript-mode"; m ]
        | _ -> ()
        if not includeSample then yield! [ "--include-sample"; "false" ]
    ]

for t in tests do
    run workDir ([ "new"; t.ShortName; "-lang"; t.Lang; "-o"; t.Name; "--debug:custom-hive"; hive ] @ templateOptions t)
    run workDir [ "sln"; solution; "add"; projectFile t.Name ]

let createdFiles = Map [ for t in tests -> t.Name, projectFiles t ]

for project, refs in references do
    run workDir ([ "add"; projectFile project; "reference" ] @ List.map projectFile refs)

run workDir [ "build"; solution; "-c"; "Release"; "-nr:false" ]

for t in tests do
    match bundledOutput t with
    | Some (root, scripts) -> checkOnlyBundles t (Path.Combine(workDir, t.Name, root)) scripts |> ignore
    | None -> ()
testPublishAfterDebug "Fs.Web"
testPublishAfterDebug "Cs.Spa"

for t in tests do
    match t.Check with
    | BuildOnly -> printfn "%s: build ok" t.Name
    | Site checks -> testSite t checks
    | StaticHtml outputDir -> testStaticHtml t outputDir
    | NpmPackage outputDir -> testNpmPackage t outputDir

checkTypeCheckRan ()
if typeScript then
    testWrongInline "Fs.Web"
    testWrongInline "Cs.Web"
if effectiveMode = "JavaScript" then checkNoDeclarations ()
testClean solution createdFiles

printfn "All %d templates passed (TypeScript mode %s%s)." tests.Length effectiveMode (if includeSample then "" else ", without sample code")
