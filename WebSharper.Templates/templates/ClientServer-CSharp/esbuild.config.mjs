import { cpSync, existsSync, readdirSync, readFileSync, rmSync, statSync } from 'fs'
import { build } from 'esbuild'

// The code generated in the build folder is only the input of the bundles. Copy just the other files
// that pages load, for example stylesheets, images and scripts that are not modules.
const isModule = code => code.trim() === '' || /^(import|export)\b/m.test(code);
const isBundleInput = file =>
  file.startsWith('Scripts/WebSharper/') && (
    file.startsWith('Scripts/WebSharper/workers/') ||
    /\.(tsx?|jsx|map|fs|cs)$/.test(file) ||
    file.endsWith('.js') && isModule(readFileSync('./build/' + file, 'utf8')));

// Debug builds write one file per class here, remove those
rmSync('./wwwroot/Scripts/WebSharper/', { recursive: true, force: true });

readdirSync('./build/', { recursive: true })
  .map(file => file.replaceAll('\\', '/'))
  .filter(file => statSync('./build/' + file).isFile() && !isBundleInput(file))
  .forEach(file => cpSync('./build/' + file, './wwwroot/' + file));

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