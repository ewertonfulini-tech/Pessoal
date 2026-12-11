// Teste de ponta a ponta da página, com a Web API simulada. Executar: npm run test:e2e
import { test, before, after } from 'node:test';
import assert from 'node:assert/strict';
import { createServer } from 'node:http';
import { readFile, mkdir, writeFile } from 'node:fs/promises';
import { createRequire } from 'node:module';
import { extname, join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const require = createRequire(import.meta.url);
const { chromium } = require('playwright');
const RAIZ = join(dirname(fileURLToPath(import.meta.url)), '..');
const SAIDA = process.env.SAIDA_E2E || join(RAIZ, 'testes', 'saida');
const ID = '951103b7-d875-24ea-8d37-fa7724013bba';
const TIPOS = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css' };

let servidor, navegador, base;

before(async () => {
  servidor = createServer(async (req, res) => {
    try {
      const caminho = new URL(req.url, 'http://x').pathname.replace(/^\/+/, '');
      if (caminho.includes('..')) throw new Error();
      const corpo = await readFile(join(RAIZ, caminho));
      res.writeHead(200, { 'Content-Type': TIPOS[extname(caminho)] || 'application/octet-stream' });
      res.end(corpo);
    } catch { res.writeHead(404); res.end(); }
  });
  await new Promise((r) => servidor.listen(0, '127.0.0.1', r));
  base = `http://127.0.0.1:${servidor.address().port}`;
  navegador = await chromium.launch();
  await mkdir(SAIDA, { recursive: true });
});

after(async () => { await navegador?.close(); servidor?.close(); });

const dadosBase = (extra = {}) => ({
  tipo: 'promocao', modeloVersao: 'promocao-2027.1',
  colaboradorNome: 'PESSOA FICTICIA 001 DE ALBUQUERQUE CAVALCANTI DE OLIVEIRA E SOUZA BRAGANÇA',
  vigenciaExtenso: '1 de fevereiro de 2027', vigenciaCompetencia: '02/2027',
  salarioAnterior: 'R$ 10.000,00', salarioAnteriorExtenso: 'dez mil reais',
  salarioNovo: 'R$ 12.000,00', salarioNovoExtenso: 'doze mil reais',
  diferenca: 'R$ 2.000,00', diferencaExtenso: 'dois mil reais', percentual: '20%',
  cargoAnterior: 'Analista de Projetos Educacionais Pleno',
  cargoNovo: 'Coordenadora de Programas de Desenvolvimento de Competências Socioemocionais e Formação de Professores',
  aprovacaoExtenso: '11 de dezembro de 2026', aprovadorNome: 'Aprovador Fictício', ...extra,
});

async function abrir({ emitir }) {
  const pagina = await navegador.newPage({ viewport: { width: 1280, height: 1000 } });
  const chamadas = [];
  await pagina.addInitScript(() => { window.__impressoes = 0; window.print = () => { window.__impressoes++; }; });
  await pagina.route('**/api/data/v9.2/**', async (rota) => {
    const nome = new URL(rota.request().url()).pathname.split('/').pop();
    const corpo = JSON.parse(rota.request().postData() || '{}');
    chamadas.push({ nome, corpo });
    const resultado = nome === 'iasp_ObterDadosCarta' ? { codigo: 'Ok', dados: dadosBase() } : emitir(corpo);
    await rota.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({ Resultado: JSON.stringify(resultado) }) });
  });
  await pagina.goto(`${base}/iasp_cartamovimento.html?id=${ID}`);
  await pagina.waitForSelector('#conteudo:not([hidden])');
  return { pagina, chamadas };
}

async function preencher(pagina) {
  await pagina.fill('#liderancaNome', 'Maria Fictícia de Almeida Prado Vasconcellos Teixeira');
  await pagina.fill('#liderancaCargo', 'Diretora Executiva de Articulação, Políticas Públicas e Desenvolvimento Institucional');
  await pagina.fill('#genteCulturaNome', 'João Fictício Responsável por Gente e Cultura');
  await pagina.fill('#dataEmissao', '2027-01-15');
}

test('emissão confirmada imprime carta A4 em uma página', async () => {
  const { pagina, chamadas } = await abrir({
    emitir: (c) => ({
      codigo: 'Ok', emissaoId: 'e1', emissaoReaproveitada: false,
      dados: dadosBase({ liderancaNome: c.LiderancaNome, liderancaCargo: c.LiderancaCargo, genteCulturaNome: c.GenteCulturaNome, dataEmissaoExtenso: '15 de janeiro de 2027' }),
    }),
  });
  await preencher(pagina);
  // Antes de confirmar, a impressão não mostra a carta.
  await pagina.emulateMedia({ media: 'print' });
  assert.equal(await pagina.isVisible('.carta-pagina'), false);
  await pagina.emulateMedia({ media: 'screen' });

  await pagina.click('#emitir');
  await pagina.waitForFunction(() => window.__impressoes === 1);
  assert.ok(await pagina.evaluate(() => document.body.classList.contains('emissao-confirmada')));
  assert.equal(chamadas.filter((c) => c.nome === 'iasp_EmitirCarta').length, 1);
  assert.match(await pagina.textContent('.carta-local'), /15 de janeiro de 2027/);
  assert.match(await pagina.textContent('.carta-corpo'), /Coordenadora de Programas/);
  assert.equal(await pagina.locator('.carta-assinatura').count(), 2);

  await pagina.screenshot({ path: join(SAIDA, 'previa-tela.png'), fullPage: true });
  await pagina.emulateMedia({ media: 'print' });
  assert.equal(await pagina.isVisible('.painel'), false, 'painel e botões ocultos na impressão');
  // Assinaturas inteiras dentro da página A4 (297 mm ≈ 1122,5 px a 96 dpi).
  const caixa = await pagina.evaluate(() => {
    const p = document.querySelector('.carta-pagina').getBoundingClientRect();
    const a = document.querySelector('.carta-assinaturas').getBoundingClientRect();
    return { altura: p.height, fimAssinaturas: a.bottom - p.top, largura: p.width };
  });
  assert.ok(caixa.fimAssinaturas <= caixa.altura, `assinaturas cortadas: ${JSON.stringify(caixa)}`);
  const pdf = await pagina.pdf({ format: 'A4', printBackground: true, preferCSSPageSize: true });
  await writeFile(join(SAIDA, 'carta-a4.pdf'), pdf);
  const paginas = (pdf.toString('latin1').match(/\/Type\s*\/Page[^s]/g) || []).length;
  assert.equal(paginas, 1);
  await pagina.close();
});

test('cancelamento durante a prévia: recusa exibida e nada impresso', async () => {
  const { pagina } = await abrir({ emitir: () => ({ codigo: 'MovimentoNaoAprovadoOuInativo', mensagem: 'A movimentação não está aprovada e ativa.', lacunas: [] }) });
  await preencher(pagina);
  await pagina.click('#emitir');
  await pagina.waitForSelector('#aviso.erro:not([hidden])');
  assert.equal(await pagina.evaluate(() => window.__impressoes), 0);
  assert.equal(await pagina.evaluate(() => document.body.classList.contains('emissao-confirmada')), false);
  await pagina.close();
});

test('alterar campos depois de confirmar exige nova confirmação', async () => {
  const { pagina } = await abrir({
    emitir: (c) => ({ codigo: 'Ok', emissaoId: 'e1', dados: dadosBase({ liderancaNome: c.LiderancaNome, liderancaCargo: c.LiderancaCargo, genteCulturaNome: c.GenteCulturaNome, dataEmissaoExtenso: '15 de janeiro de 2027' }) }),
  });
  await preencher(pagina);
  await pagina.click('#emitir');
  await pagina.waitForFunction(() => window.__impressoes === 1);
  await pagina.fill('#liderancaNome', 'Outra pessoa');
  assert.equal(await pagina.evaluate(() => document.body.classList.contains('emissao-confirmada')), false);
  await pagina.close();
});

test('dados com marcação HTML são exibidos como texto', async () => {
  const pagina = await navegador.newPage();
  await pagina.route('**/api/data/v9.2/**', (rota) => rota.fulfill({
    status: 200, contentType: 'application/json',
    body: JSON.stringify({ Resultado: JSON.stringify({ codigo: 'Ok', dados: dadosBase({ colaboradorNome: '<img src=x onerror="window.__xss=1">' }) }) }),
  }));
  await pagina.goto(`${base}/iasp_cartamovimento.html?id=${ID}`);
  await pagina.waitForSelector('.carta-pagina');
  assert.equal(await pagina.evaluate(() => window.__xss), undefined);
  assert.equal(await pagina.locator('.carta-pagina img[src="x"]').count(), 0);
  await pagina.close();
});

test('pendência mostra lacunas e não abre formulário', async () => {
  const pagina = await navegador.newPage();
  await pagina.route('**/api/data/v9.2/**', (rota) => rota.fulfill({
    status: 200, contentType: 'application/json',
    body: JSON.stringify({ Resultado: JSON.stringify({ codigo: 'Pendente', mensagem: 'Dados históricos incompletos.', lacunas: ['Cargo anterior'] }) }),
  }));
  await pagina.goto(`${base}/iasp_cartamovimento.html?id=${ID}`);
  await pagina.waitForSelector('#aviso.erro:not([hidden])');
  assert.match(await pagina.textContent('#aviso'), /Cargo anterior/);
  assert.equal(await pagina.isVisible('#formulario'), false);
  await pagina.close();
});
