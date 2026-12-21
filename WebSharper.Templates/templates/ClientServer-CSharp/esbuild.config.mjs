import { cpSync, readdirSync, existsSync } from 'fs'
import { build } from 'esbuild'

cpSync('./build/', './wwwroot/', { recursive: true });

const prebundles = readdirSync('./build/Scripts/WebSharper/WebSharper.ClientServer.CSharp/');

prebundles.forEach(file => {
//#if (TypeScriptOutput)
  // with "ts": true in wsconfig.json, the bundles are also written as TypeScript, esbuild uses that
  if (file.endsWith('.ts') && !file.endsWith('.d.ts')) {
//#else
  if (file.endsWith('.js')) {
//#endif
    var options =
    {
      entryPoints: ['./build/Scripts/WebSharper/WebSharper.ClientServer.CSharp/' + file],
      bundle: true,
      minify: true,
      format: 'iife',
//#if (TypeScriptOutput)
      outfile: 'wwwroot/Scripts/WebSharper/' + file.replace(/\.ts$/, '.js'),
      // class fields without a value are only type declarations
      tsconfigRaw: { compilerOptions: { useDefineForClassFields: false } },
//#else
      outfile: 'wwwroot/Scripts/WebSharper/' + file,
//#endif
      globalName: 'wsbundle'
    };

    console.log("Bundling:", file);
    build(options);
  }
});

if (existsSync('./build/Scripts/WebSharper/workers/')) { 
  const workers = readdirSync('./build/Scripts/WebSharper/workers/');

  workers.forEach(file => {
    if (file.endsWith('.js')) {
      var options =
      {
        entryPoints: ['./build/Scripts/WebSharper/workers/' + file],
        bundle: true,
        minify: true,
        format: 'iife',
        outfile: 'wwwroot/Scripts/WebSharper/workers/' + file,
      };

      console.log("Bundling worker:", file);
      build(options);
    }
  });
}