import { test } from 'node:test';
import assert from 'node:assert/strict';
import { montarParagrafo, montarCarta, criarFluxo, criarApi, validarGuid, normalizar, ErroCarta } from '../iasp_cartas.js';

const ID = '951103b7-d875-24ea-8d37-fa7724013bba';
const dados = (extra = {}) => ({
  tipo: 'merito', modeloVersao: 'merito-2027.1', colaboradorNome: 'PESSOA FICTICIA 001',
  vigenciaExtenso: '1 de fevereiro de 2027', vigenciaCompetencia: '02/2027',
  salarioAnterior: 'R$ 10.000,00', salarioAnteriorExtenso: 'dez mil reais',
  salarioNovo: 'R$ 12.000,00', salarioNovoExtenso: 'doze mil reais', percentual: '20%', ...extra,
});

test('parágrafo substitui campos e mantém texto', () => {
  const s = montarParagrafo('De {a} para {b}.', { a: 'X', b: '<b>Y</b>' });
  assert.deepEqual(s, [{ texto: 'De ' }, { campo: 'a', valor: 'X' }, { texto: ' para ' }, { campo: 'b', valor: '<b>Y</b>' }, { texto: '.' }]);
});

test('campo ausente ou vazio impede a carta', () => {
  assert.throws(() => montarParagrafo('{a}', {}), (e) => e.codigo === 'CampoAusente');
  assert.throws(() => montarParagrafo('{a}', { a: '  ' }), (e) => e.codigo === 'CampoAusente');
});

test('promoção sem cargo não é montada', () => {
  assert.throws(() => montarCarta(dados({ tipo: 'promocao', modeloVersao: 'promocao-2027.1' })), (e) => e.codigo === 'CampoAusente');
});

test('modelo inexistente não cai para outro modelo', () => {
  assert.throws(() => montarCarta(dados({ modeloVersao: 'merito-1999' })), (e) => e.codigo === 'ModeloInexistente');
  assert.throws(() => montarCarta(dados({ modeloVersao: 'constructor' })), (e) => e.codigo === 'ModeloInexistente');
});

test('modelo de promoção não serve para mérito', () => {
  assert.throws(() => montarCarta(dados({ modeloVersao: 'promocao-2027.1', cargoAnterior: 'A', cargoNovo: 'B' })), (e) => e.codigo === 'ModeloIncompativel');
});

test('mérito usa modelo de mérito', () => {
  const c = montarCarta(dados());
  assert.equal(c.modelo.tipo, 'merito');
  assert.equal(c.modelo.provisorio, true);
});

test('validarGuid recusa injeção de filtro', () => {
  assert.equal(validarGuid('{' + ID.toUpperCase() + '}'), ID);
  assert.throws(() => validarGuid(`${ID} or 1 eq 1`));
  assert.throws(() => validarGuid(''));
});

test('normalizar colapsa espaços como o servidor', () => {
  assert.equal(normalizar('  Ana    Souza '), 'Ana Souza');
});

function apiFalsa(respostas) {
  const chamadas = [];
  return {
    chamadas,
    obterDados: async () => respostas.obter,
    emitir: async (id, chave, s) => {
      chamadas.push({ id, chave, s });
      const r = respostas.emitir.shift();
      if (r instanceof Error) throw r;
      return r;
    },
  };
}
const ok = { codigo: 'Ok', dados: dados({ liderancaNome: 'L', liderancaCargo: 'C', genteCulturaNome: 'G', dataEmissaoExtenso: '15 de janeiro de 2027' }), emissaoId: 'e1', emissaoReaproveitada: false };
const sinal = { liderancaNome: 'L', liderancaCargo: 'C', genteCulturaNome: 'G', dataEmissao: '2027-01-15' };
const semEspera = { esperar: async () => {} };

test('sem resposta: repete com a mesma chave e só confirma com Ok', async () => {
  let n = 0;
  const api = apiFalsa({ emitir: [new ErroCarta('SemResposta', 'x'), { ...ok, emissaoReaproveitada: true }] });
  const f = criarFluxo({ api, gerarChave: () => `k${++n}`, ...semEspera });
  const r = await f.emitir(ID, sinal);
  assert.equal(r.reaproveitada, true);
  assert.deepEqual(api.chamadas.map((c) => c.chave), ['k1', 'k1']);
});

test('sem resposta em todas as tentativas: erro, nada confirmado', async () => {
  const api = apiFalsa({ emitir: [new ErroCarta('SemResposta'), new ErroCarta('SemResposta'), new ErroCarta('SemResposta')] });
  const f = criarFluxo({ api, gerarChave: () => 'k', ...semEspera });
  await assert.rejects(f.emitir(ID, sinal), (e) => e.codigo === 'SemResposta');
  assert.equal(api.chamadas.length, 3);
});

test('recusa do servidor (cancelamento durante a prévia) não é repetida nem confirmada', async () => {
  const api = apiFalsa({ emitir: [{ codigo: 'MovimentoNaoAprovadoOuInativo', mensagem: 'm', lacunas: [] }] });
  const f = criarFluxo({ api, gerarChave: () => 'k', ...semEspera });
  await assert.rejects(f.emitir(ID, sinal), (e) => e.codigo === 'MovimentoNaoAprovadoOuInativo');
  assert.equal(api.chamadas.length, 1);
});

test('erro do servidor com resposta não é repetido', async () => {
  const api = apiFalsa({ emitir: [new ErroCarta('ErroServidor', '500')] });
  const f = criarFluxo({ api, gerarChave: () => 'k', ...semEspera });
  await assert.rejects(f.emitir(ID, sinal), (e) => e.codigo === 'ErroServidor');
  assert.equal(api.chamadas.length, 1);
});

test('mudar signatários gera nova chave; repetir igual (com espaços) mantém', async () => {
  let n = 0;
  const api = apiFalsa({ emitir: [ok, ok, ok] });
  const f = criarFluxo({ api, gerarChave: () => `k${++n}`, ...semEspera });
  await f.emitir(ID, sinal);
  await f.emitir(ID, { ...sinal, liderancaNome: '  L ' });
  await f.emitir(ID, { ...sinal, liderancaNome: 'Outra' });
  assert.deepEqual(api.chamadas.map((c) => c.chave), ['k1', 'k1', 'k2']);
});

test('abrir propaga pendência com lacunas', async () => {
  const api = apiFalsa({ obter: { codigo: 'Pendente', mensagem: 'm', lacunas: ['Cargo anterior'] } });
  const f = criarFluxo({ api });
  await assert.rejects(f.abrir(ID), (e) => e.codigo === 'Pendente' && e.lacunas[0] === 'Cargo anterior');
});

test('api: corpo da ação e leitura do Resultado', async () => {
  let pedido;
  const fetchFn = async (url, op) => {
    pedido = { url, op };
    return { ok: true, status: 200, text: async () => JSON.stringify({ Resultado: JSON.stringify({ codigo: 'Ok' }) }) };
  };
  const api = criarApi({ urlBase: 'https://org.exemplo/', fetchFn });
  const r = await api.emitir(ID, ID, sinal);
  assert.equal(r.codigo, 'Ok');
  assert.equal(pedido.url, 'https://org.exemplo/api/data/v9.2/iasp_EmitirCarta');
  assert.equal(pedido.op.method, 'POST');
  assert.deepEqual(JSON.parse(pedido.op.body), {
    MovimentacaoId: ID, ChaveIdempotencia: ID, LiderancaNome: 'L', LiderancaCargo: 'C', GenteCulturaNome: 'G', DataEmissao: '2027-01-15',
  });
});

test('api: falha de rede vira SemResposta; HTTP com erro vira ErroServidor', async () => {
  const rede = criarApi({ urlBase: 'https://o', fetchFn: async () => { throw new TypeError('Failed to fetch'); } });
  await assert.rejects(rede.obterDados(ID), (e) => e.codigo === 'SemResposta');
  const http = criarApi({ urlBase: 'https://o', fetchFn: async () => ({ ok: false, status: 500, text: async () => '{"error":{"message":"Cartas: configuração"}}' }) });
  await assert.rejects(http.obterDados(ID), (e) => e.codigo === 'ErroServidor' && e.message === 'Cartas: configuração');
});

test('api: situações em lotes de 50 e 403 sem cartas', async () => {
  const urls = [];
  const ids = Array.from({ length: 51 }, (_, i) => `00000000-0000-0000-0000-${String(i + 1).padStart(12, '0')}`);
  const api = criarApi({
    urlBase: 'https://o',
    fetchFn: async (url) => { urls.push(url); return { ok: true, status: 200, json: async () => ({ value: [{ _iasp_movimentacaoid_value: ids[0], iasp_situacao: 'Completo' }] }) }; },
  });
  const m = await api.situacoes(ids);
  assert.equal(urls.length, 2);
  assert.equal(m.get(ids[0]), 'Completo');
  const negado = criarApi({ urlBase: 'https://o', fetchFn: async () => ({ ok: false, status: 403 }) });
  assert.equal((await negado.situacoes([ID])).size, 0);
});
