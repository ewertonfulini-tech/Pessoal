// Gera iasp_cartas_fontes.css com a Barlow embutida (o Dataverse não aceita arquivos de
// fonte como web resource; CSS sim). Executar: node fontes/gerar-css.mjs
import { readFile, writeFile } from 'node:fs/promises';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
const aqui = dirname(fileURLToPath(import.meta.url));
const face = async (peso) => {
  const b64 = (await readFile(join(aqui, `barlow-${peso}.woff2`))).toString('base64');
  return `@font-face { font-family: "Barlow IAS"; font-weight: ${peso}; font-style: normal; font-display: block; src: url(data:font/woff2;base64,${b64}) format("woff2"); }`;
};
const css = `/* Gerado por fontes/gerar-css.mjs — não editar. Barlow, SIL Open Font License 1.1 (iasp_cartas_barlow_OFL.txt). */\n${await face(400)}\n${await face(700)}\n`;
await writeFile(join(aqui, '..', 'iasp_cartas_fontes.css'), css);
console.log('iasp_cartas_fontes.css', css.length, 'bytes');
