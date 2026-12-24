const fs = require('node:fs');
const path = require('node:path');
const esbuild = require('esbuild');
const base = path.join(__dirname, '../Market.Web/wwwroot');
const read = name => fs.readFileSync(path.join(base, name), 'utf8');
const script = esbuild.buildSync({
  entryPoints: [path.join(base, 'app.js')],
  bundle: true, minify: true, format: 'iife', target: 'es2020', write: false,
  define: { 'window.NARIN_DESKTOP_BUILD': 'true' }
}).outputFiles[0].text;
const logo = 'data:image/svg+xml;base64,' + Buffer.from(read('logo.svg')).toString('base64');
const page = read('index.html')
  .replace(/<link [^>]+>|<script [^>]+><\/script>/g, '')
  .replace('</head>', () => `
    <meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src data:; style-src 'nonce-@@NONCE@@'; script-src 'nonce-@@NONCE@@'; base-uri 'none'; form-action 'none'">
    <style nonce="@@NONCE@@">${read('style.css')}</style></head>`)
  .replace('</body>', () => `<script nonce="@@NONCE@@">window.NarinWords=${JSON.stringify(read("strings.txt"))};window.NarinStart=@@CONFIG@@;\n${script.replaceAll('logo.svg',logo)}</script></body>`);
fs.mkdirSync(path.join(__dirname,'obj'), { recursive: true });
fs.writeFileSync(path.join(__dirname,'obj','desktop.html'),page);
