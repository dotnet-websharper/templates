import { cpSync, existsSync, readdirSync, readFileSync, rmSync, statSync } from 'fs'
import { build } from 'esbuild'

// The code generated in the build folder is only the input of the bundles. Copy just the other files
// that pages load, for example stylesheets, images and scripts that are not modules.
const isModule = code => code.trim() === '' || /^(import|export)\b/m.test(code);
const isBundleInput = file =>
  /^(Source|workers|WebSharper\.Core\.JavaScript)\//.test(file) ||
  /\.(tsx?|jsx|map|head\.html)$/.test(file) ||
  file.endsWith('.js') && isModule(readFileSync('./build/' + file, 'utf8'));

readdirSync('./build/', { recursive: true })
  .map(file => file.replaceAll('\\', '/'))
  .filter(file => statSync('./build/' + file).isFile())
  .forEach(file => {
    if (isBundleInput(file)) {
      // Debug builds write these to wwwroot too, remove them
      rmSync('./wwwroot/Scripts/' + file, { force: true });
    } else {
      cpSync('./build/' + file, './wwwroot/Scripts/' + file);
    }
  });

const prebundles = readdirSync('./build/');

prebundles.forEach(file => {
  if (file.endsWith('.js')) {
//#if (TypeScriptOutput)
    // with "ts": true in wsconfig.json, the bundle is also written as TypeScript, esbuild uses that
    const typeScript = file.replace(/(\.min)?\.js$/, '.ts');
    const source = prebundles.includes(typeScript) ? typeScript : file;
//#endif
    var options =
    {
//#if (TypeScriptOutput)
      entryPoints: ['./build/' + source],
      // class fields without a value are only type declarations
      tsconfigRaw: { compilerOptions: { useDefineForClassFields: false } },
//#else
      entryPoints: ['./build/' + file],
//#endif
      bundle: true,
      minify: true,
      format: 'iife',
      outfile: 'wwwroot/Scripts/' + file,
      globalName: 'wsbundle'
    };

    console.log("Bundling:", file);
    build(options);
  }
});

if (existsSync('./build/workers/')) {
  const workers = readdirSync('./build/workers/');

  workers.forEach(file => {
    if (file.endsWith('.js')) {
      var options =
      {
        entryPoints: ['./build/workers/' + file],
        bundle: true,
        minify: true,
        format: 'iife',
        outfile: 'wwwroot/Scripts/workers/' + file,
      };

      console.log("Bundling worker:", file);
      build(options);
    }
  });
}