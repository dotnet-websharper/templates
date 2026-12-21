import { cpSync, readdirSync, existsSync } from 'fs'
import { build } from 'esbuild'

cpSync('./build/', './wwwroot/Scripts/', { recursive: true });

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