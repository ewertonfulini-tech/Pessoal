// Testes da integração aplicada em iasp_resumoorcamentario.html.
// A página não fica no repositório; informe a cópia gerada por aplicar.py:
//   RESUMO_HTML=/caminho/resumo_novo.html node --test integracao-resumo/integracao.test.cjs
'use strict';
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');

const caminho = process.env.RESUMO_HTML;
const pular = !caminho || !fs.existsSync(caminho);
const pagina = pular ? '' : fs.readFileSync(caminho, 'utf8');

function modulo(inicio, fim, nome) {
  const a = pagina.indexOf(inicio), b = pagina.indexOf(fim, a);
  assert.ok(a >= 0 && b > a, 'módulo ' + nome + ' não encontrado');
  return new Function('crypto', pagina.slice(a, b) + '\nreturn ' + nome + ';')(globalThis.crypto);
}
const servico = () => modulo('const MeritCommandService=(()=>{', "if(typeof module!=='undefined')module.exports=MeritCommandService;", 'MeritCommandService');
// Primeiro e-mail da lista de aprovadores da própria página (não fica no repositório).
const autorizado = () => /allowed=new Set\(\['([^']+)'/.exec(pagina)[1];
const aprovacao = () => modulo('const DirectMeritApproval=(()=>{', "if(typeof module!=='undefined')module.exports=DirectMeritApproval;", 'DirectMeritApproval');

// Host do DEV lido da própria página (não fica no repositório).
const ORIGEM = pular ? '' : 'https://' + /const HOST='([^']+)'/.exec(pagina)[1];
const POL = '11111111-1111-4111-8111-111111111111', MOV = '22222222-2222-4222-8222-222222222222', REQ = '33333333-3333-4333-8333-333333333333';
const valores = { policyId: POL, movementId: MOV, requestId: REQ, incrementalCost: 1234.56, costAttested: true, expectedMovementVersion: '2871131' };

function resposta(partes, status = 200) {
  const corpo = partes.map(([s, json]) => '--batchresponse_x\r\nContent-Type: multipart/mixed; boundary=changesetresponse_y\r\n\r\n--changesetresponse_y\r\nContent-Type: application/http\r\n\r\nHTTP/1.1 ' + s + ' X\r\nContent-Type: application/json; odata.metadata=minimal\r\nOData-Version: 4.0\r\n\r\n' + JSON.stringify(json) + '\r\n--changesetresponse_y--').join('\r\n') + '\r\n--batchresponse_x--\r\n';
  return new Response(corpo, { status, headers: { 'Content-Type': 'multipart/mixed; boundary=batchresponse_x', 'x-ms-service-request-id': '44444444-4444-4444-8444-444444444444' } });
}

function montar(fetchFn) {
  const chamadas = [];
  const request = async (path, opts) => { chamadas.push({ path, opts }); return fetchFn(path, opts); };
  const s = servico().create({ request, origin: ORIGEM, installationReady: async () => true });
  return { s, chamadas };
}

test('com dados da carta, aprovação e registro vão no mesmo changeset', { skip: pular }, async () => {
  const { s, chamadas } = montar(() => resposta([[200, { Used: 9000, Remaining: 89183.28 }], [200, { Resultado: '{"codigo":"Registrado"}' }]]));
  const op = s.prepareConsumption(valores);
  const r = await s.execute(op, { humanConfirmed: true, companion: { SalarioAnterior: 2500, SalarioNovo: 3000, CargoAnterior: null } });
  assert.equal(r.outcome, 'confirmed');
  assert.equal(r.used, 9000);
  assert.equal(chamadas.length, 1);
  assert.equal(chamadas[0].path, '/api/data/v9.2/$batch');
  const corpo = chamadas[0].opts.body;
  assert.match(chamadas[0].opts.headers['Content-Type'], /^multipart\/mixed; boundary=batch_/);
  const cs = /boundary=(changeset_[^\r\n]+)/.exec(corpo)[1];
  assert.equal(corpo.split('--' + cs + '\r\n').length - 1, 2, 'duas requisições no mesmo changeset');
  assert.ok(corpo.indexOf('iasp_AprovarMovimentoMerito') < corpo.indexOf('iasp_RegistrarDadosCarta'), 'aprovação primeiro');
  const carta = JSON.parse(corpo.slice(corpo.lastIndexOf('{"PoliticaId"'), corpo.indexOf('}', corpo.lastIndexOf('{"PoliticaId"')) + 1));
  assert.deepEqual(carta, { PoliticaId: POL, MovimentacaoId: MOV, SolicitacaoId: REQ, SalarioAnterior: 2500, SalarioNovo: 3000 });
  assert.match(corpo, new RegExp('POST ' + ORIGEM.replace(/\./g, '\\.') + '/api/data/v9\\.2/iasp_RegistrarDadosCarta HTTP/1\\.1'));
});

test('sem dados da carta, o envio continua igual ao original', { skip: pular }, async () => {
  const { s, chamadas } = montar(() => new Response(JSON.stringify({ Used: 1, Remaining: 2 }), { status: 200 }));
  await s.execute(s.prepareConsumption(valores), { humanConfirmed: true });
  assert.equal(chamadas[0].path, '/api/data/v9.2/iasp_AprovarMovimentoMerito');
  assert.equal(chamadas[0].opts.headers['Content-Type'], 'application/json');
});

test('recusa da carta dentro do lote vira comando recusado (nada gravado)', { skip: pular }, async () => {
  const { s } = montar(() => resposta([[400, { error: { code: '0x80040265', message: 'Cartas: aprovação não concluída porque o novo salário não corresponde ao percentual da movimentação.' } }]]));
  await assert.rejects(
    s.execute(s.prepareConsumption(valores), { humanConfirmed: true, companion: { SalarioAnterior: 2500, SalarioNovo: 3100 } }),
    e => e.outcome === 'rejected' && /400/.test(e.message) && /não corresponde ao percentual/.test(e.message) && /44444444/.test(e.message));
});

test('lote sem as duas respostas confirmadas é tratado como incerto', { skip: pular }, async () => {
  const { s } = montar(() => resposta([[200, { Used: 1, Remaining: 2 }]]));
  await assert.rejects(s.execute(s.prepareConsumption(valores), { humanConfirmed: true, companion: { SalarioAnterior: 2500, SalarioNovo: 3000 } }),
    e => e.outcome === 'unknown');
  const { s: s2 } = montar(() => new Response('falha', { status: 503 }));
  await assert.rejects(s2.execute(s2.prepareConsumption(valores), { humanConfirmed: true, companion: { SalarioAnterior: 2500, SalarioNovo: 3000 } }),
    e => e.outcome === 'unknown');
});

test('dados da carta inválidos são barrados antes de qualquer envio', { skip: pular }, async () => {
  for (const c of [{ SalarioAnterior: 3000, SalarioNovo: 2500 }, { SalarioAnterior: 2500.001, SalarioNovo: 3000 }, { SalarioAnterior: 2500, SalarioNovo: 3000, CargoAnterior: 'x'.repeat(201) }]) {
    const { s, chamadas } = montar(() => { throw Error('não deveria enviar'); });
    await assert.rejects(s.execute(s.prepareConsumption(valores), { humanConfirmed: true, companion: c }));
    assert.equal(chamadas.length, 0);
  }
});

test('aprovação direta envia salários da conferência e cargo anterior do mês', { skip: pular }, async () => {
  const D = aprovacao();
  const enviados = [];
  const linha = tipo => ({ statecode: 0, iasp_situacaodomovimento: 'Proposta', iasp_tipodemovimento: tipo, _iasp_cenarioorcamentario_value: 'cen', iasp_competencia: '2027-02-01T00:00:00Z', _iasp_pessoa_value: 'p1', iasp_movimentosalarialid: MOV, '@odata.etag': 'W/"2871131"' });
  for (const [tipo, esperado] of [
    ['Mérito', { SalarioAnterior: 2500, SalarioNovo: 3000, CargoAnterior: null }],
    ['Promoção', { SalarioAnterior: 2500, SalarioNovo: 3000, CargoAnterior: 'Analista de Plataformas Digitais II' }],
    ['Enquadramento', null]]) {
    const estimativa = { version: '2871131', fingerprint: 'f', amount: 100, before: 2500.004, after: 2999.996, months: [{ month: '2027-01', baseRole: 'X' }, { month: '2027-02', baseRole: 'Analista de Plataformas Digitais II', simulatedRole: 'Coord' }] };
    const fluxo = D.create({
      identity: async () => ({ email: autorizado() }), installationReady: async () => true,
      readMovement: async () => linha(tipo),
      readPolicy: async () => ({ policyId: POL, scenarioId: 'cen', year: 2027, remaining: 1e6, document: { references: [{ personId: 'p1' }], ledger: [], promotionConsumes: true } }),
      estimateCost: async () => estimativa,
      journal: { prepareConsumption: async v => ({ payload: v }), execute: async (op, o) => { enviados.push(o.companion); }, reconcile: async () => ({ outcome: 'matched' }) },
    });
    const t = await fluxo.review(MOV, { scenarioId: 'cen', year: 2027 });
    await fluxo.approve(t, 100, true);
    assert.deepEqual(enviados.pop(), esperado, tipo);
  }
});

test('evolução salarial ganha a coluna Carta e a consulta de situação', { skip: pular }, () => {
  assert.match(pagina, /<th>Salário após ajuste<\/th><th>Carta<\/th>/);
  assert.match(pagina, /iasp_cartainstantaneos\?\$select=_iasp_movimentacaoid_value,iasp_situacao/);
  assert.match(pagina, /\/WebResources\/iasp_cartamovimento\.html\?id='\+encodeURIComponent\(r\.movementId\)/);
});
