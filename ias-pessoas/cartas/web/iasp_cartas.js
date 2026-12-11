// Lógica da prévia e emissão das cartas. Sem dependências; funciona no navegador (web resource)
// e no Node (testes). A interface não decide elegibilidade nem valores: exibe o que o servidor
// devolve e só imprime após o servidor registrar a emissão.

import { MODELOS } from './iasp_cartas_modelos.js';

export const CAMPOS_EMISSAO = ['liderancaNome', 'liderancaCargo', 'genteCulturaNome', 'dataEmissaoExtenso'];
const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export class ErroCarta extends Error {
  constructor(codigo, mensagem, lacunas = []) {
    super(mensagem);
    this.codigo = codigo;
    this.lacunas = lacunas;
  }
}

export function validarGuid(id) {
  const t = String(id ?? '').replace(/[{}]/g, '').trim();
  if (!GUID.test(t)) throw new ErroCarta('DadosInvalidos', 'Identificador inválido.');
  return t.toLowerCase();
}

/** Normaliza como o servidor: apara e colapsa espaços. */
export function normalizar(texto) {
  return String(texto ?? '').trim().split(/[\s ]+/).filter(Boolean).join(' ').normalize('NFC');
}

// ---------------------------------------------------------------- Web API

/**
 * Adaptador da Web API. `fetchFn` e `urlBase` são injetáveis para testes.
 * As duas Custom APIs são ações (POST) e devolvem { Resultado: "<json>" }.
 */
export function criarApi({ urlBase, fetchFn = globalThis.fetch, tempoLimiteMs = 30000 } = {}) {
  if (!urlBase) throw new Error('urlBase obrigatória');
  const base = urlBase.replace(/\/+$/, '') + '/api/data/v9.2/';

  async function post(nome, corpo) {
    const ctrl = typeof AbortController !== 'undefined' ? new AbortController() : null;
    const timer = ctrl ? setTimeout(() => ctrl.abort(), tempoLimiteMs) : null;
    try {
      const resp = await fetchFn(base + nome, {
        method: 'POST',
        credentials: 'same-origin',
        headers: {
          'Content-Type': 'application/json; charset=utf-8',
          Accept: 'application/json',
          'OData-MaxVersion': '4.0',
          'OData-Version': '4.0',
        },
        body: JSON.stringify(corpo),
        signal: ctrl ? ctrl.signal : undefined,
      });
      const texto = await resp.text();
      if (!resp.ok) {
        let msg = `Erro ${resp.status}`;
        try { msg = JSON.parse(texto).error.message || msg; } catch { /* corpo não JSON */ }
        // 4xx/5xx com corpo: o servidor respondeu; não é falha de rede.
        throw new ErroCarta('ErroServidor', msg);
      }
      const r = JSON.parse(JSON.parse(texto).Resultado);
      return r;
    } catch (e) {
      if (e instanceof ErroCarta) throw e;
      // Sem resposta (rede, tempo esgotado): o resultado é desconhecido.
      throw new ErroCarta('SemResposta', 'Sem resposta do servidor.');
    } finally {
      if (timer) clearTimeout(timer);
    }
  }

  return {
    obterDados: (movimentacaoId) =>
      post('iasp_ObterDadosCarta', { MovimentacaoId: validarGuid(movimentacaoId) }),
    emitir: (movimentacaoId, chave, s) =>
      post('iasp_EmitirCarta', {
        MovimentacaoId: validarGuid(movimentacaoId),
        ChaveIdempotencia: validarGuid(chave),
        LiderancaNome: s.liderancaNome,
        LiderancaCargo: s.liderancaCargo,
        GenteCulturaNome: s.genteCulturaNome,
        DataEmissao: s.dataEmissao,
      }),
    /**
     * Situação dos instantâneos de várias movimentações numa única consulta (coluna Documento).
     * Retorna Map movimentacaoId → 'Completo' | 'Pendente'. Ausente = sem instantâneo.
     */
    async situacoes(movimentacaoIds) {
      const ids = [...new Set(movimentacaoIds.map(validarGuid))];
      const mapa = new Map();
      for (let i = 0; i < ids.length; i += 50) {
        const lote = ids.slice(i, i + 50);
        const filtro = lote.map((id) => `_iasp_movimentacaoid_value eq ${id}`).join(' or ');
        const url = base + 'iasp_cartainstantaneos?$select=_iasp_movimentacaoid_value,iasp_situacao&$filter=' +
          encodeURIComponent(filtro);
        const resp = await fetchFn(url, {
          method: 'GET', credentials: 'same-origin',
          headers: { Accept: 'application/json', 'OData-MaxVersion': '4.0', 'OData-Version': '4.0' },
        });
        if (resp.status === 403) return mapa; // sem acesso: nenhuma carta disponível
        if (!resp.ok) throw new ErroCarta('ErroServidor', `Erro ${resp.status}`);
        for (const l of (await resp.json()).value) mapa.set(l._iasp_movimentacaoid_value, l.iasp_situacao);
      }
      return mapa;
    },
  };
}

// ---------------------------------------------------------------- Modelo

export function obterModelo(versao, modelos = MODELOS) {
  const m = Object.prototype.hasOwnProperty.call(modelos, versao) ? modelos[versao] : null;
  if (!m) throw new ErroCarta('ModeloInexistente', `Modelo "${versao}" não encontrado. A carta não será gerada com outro modelo.`);
  return m;
}

/**
 * Converte um parágrafo do modelo em segmentos [{texto}|{campo, valor}].
 * Campo ausente ou vazio é erro: nunca se imprime carta com lacuna.
 */
export function montarParagrafo(modelo, dados) {
  const segmentos = [];
  const re = /\{([a-zA-Z]+)\}/g;
  let ultimo = 0;
  let m;
  while ((m = re.exec(modelo)) !== null) {
    if (m.index > ultimo) segmentos.push({ texto: modelo.slice(ultimo, m.index) });
    const campo = m[1];
    const valor = dados[campo];
    if (valor === undefined || valor === null || String(valor).trim() === '') {
      throw new ErroCarta('CampoAusente', `Campo "${campo}" sem valor.`, [campo]);
    }
    segmentos.push({ campo, valor: String(valor) });
    ultimo = re.lastIndex;
  }
  if (ultimo < modelo.length) segmentos.push({ texto: modelo.slice(ultimo) });
  return segmentos;
}

export function montarCarta(dados, modelos = MODELOS) {
  const modelo = obterModelo(dados.modeloVersao, modelos);
  if (modelo.tipo !== dados.tipo) {
    throw new ErroCarta('ModeloIncompativel', `Modelo "${dados.modeloVersao}" não corresponde ao tipo "${dados.tipo}".`);
  }
  return {
    modelo,
    paragrafos: modelo.paragrafos.map((p) => montarParagrafo(p, dados)),
  };
}

/** Renderiza no DOM usando apenas textContent (sem innerHTML com dados). */
export function renderizarCarta(documento, destino, carta, dados) {
  destino.replaceChildren();
  const pagina = documento.createElement('article');
  pagina.className = 'carta-pagina' + (carta.modelo.provisorio ? ' carta-provisoria' : '');
  if (carta.modelo.provisorio) {
    const marca = documento.createElement('div');
    marca.className = 'carta-marca';
    marca.textContent = 'MODELO PROVISÓRIO — SEM VALIDADE';
    pagina.append(marca);
  }
  const cab = documento.createElement('header');
  cab.className = 'carta-cabecalho';
  if (carta.modelo.timbre) {
    const img = documento.createElement('img');
    img.src = '/WebResources/' + carta.modelo.timbre;
    img.alt = 'Instituto Ayrton Senna';
    cab.append(img);
  }
  pagina.append(cab);

  const local = documento.createElement('p');
  local.className = 'carta-local';
  local.textContent = `${carta.modelo.local}, ${dados.dataEmissaoExtenso ?? '[data de emissão]'}.`;
  pagina.append(local);

  const corpo = documento.createElement('section');
  corpo.className = 'carta-corpo';
  for (const segs of carta.paragrafos) {
    const p = documento.createElement('p');
    for (const s of segs) {
      if (s.texto !== undefined) p.append(documento.createTextNode(s.texto));
      else {
        const span = documento.createElement('span');
        span.className = 'carta-campo';
        span.dataset.campo = s.campo;
        span.textContent = s.valor;
        p.append(span);
      }
    }
    corpo.append(p);
  }
  pagina.append(corpo);

  const ass = documento.createElement('footer');
  ass.className = 'carta-assinaturas';
  for (const [nome, cargo] of [
    [dados.liderancaNome, dados.liderancaCargo],
    [dados.genteCulturaNome, 'Gente e Cultura'],
  ]) {
    const bloco = documento.createElement('div');
    bloco.className = 'carta-assinatura';
    const linha = documento.createElement('div');
    linha.className = 'carta-linha';
    const n = documento.createElement('div');
    n.className = 'carta-assinatura-nome';
    n.textContent = nome || '[nome]';
    const c = documento.createElement('div');
    c.className = 'carta-assinatura-cargo';
    c.textContent = cargo || '[cargo]';
    bloco.append(linha, n, c);
    ass.append(bloco);
  }
  pagina.append(ass);
  destino.append(pagina);
  return pagina;
}

// ---------------------------------------------------------------- Fluxo de emissão

/**
 * Controla a emissão com idempotência:
 * - a chave é gerada ao abrir a prévia e mantida enquanto os signatários não mudarem;
 * - sem resposta → repete com a MESMA chave (o servidor devolve a emissão já gravada);
 * - imprime somente após resposta Ok do servidor;
 * - qualquer recusa (inclusive cancelamento durante a prévia) impede a impressão.
 */
export function criarFluxo({ api, gerarChave = () => globalThis.crypto.randomUUID(), tentativas = 3, esperar = (ms) => new Promise((r) => setTimeout(r, ms)) }) {
  let chave = null;
  let assinaturaDaChave = null;

  function chavePara(s) {
    const assinatura = JSON.stringify([normalizar(s.liderancaNome), normalizar(s.liderancaCargo), normalizar(s.genteCulturaNome), s.dataEmissao]);
    if (chave === null || assinatura !== assinaturaDaChave) {
      chave = gerarChave();
      assinaturaDaChave = assinatura;
    }
    return chave;
  }

  return {
    async abrir(movimentacaoId) {
      chave = null; assinaturaDaChave = null;
      const r = await api.obterDados(movimentacaoId);
      if (r.codigo !== 'Ok') throw new ErroCarta(r.codigo, r.mensagem, r.lacunas);
      montarCarta(r.dados); // valida modelo e campos antes de exibir
      return r.dados;
    },

    /** Retorna os dados confirmados pelo servidor; quem chama imprime somente depois disso. */
    async emitir(movimentacaoId, s) {
      const k = chavePara(s);
      let ultimoErro;
      for (let i = 0; i < tentativas; i++) {
        try {
          const r = await api.emitir(movimentacaoId, k, s);
          if (r.codigo !== 'Ok') throw new ErroCarta(r.codigo, r.mensagem, r.lacunas);
          const carta = montarCarta(r.dados);
          return { dados: r.dados, carta, emissaoId: r.emissaoId, reaproveitada: r.emissaoReaproveitada };
        } catch (e) {
          if (!(e instanceof ErroCarta) || e.codigo !== 'SemResposta') throw e;
          ultimoErro = e;
          await esperar(1000 * (i + 1));
        }
      }
      throw new ErroCarta('SemResposta',
        'Não foi possível confirmar o registro da emissão. Nada foi impresso. Tente novamente: a mesma emissão será reaproveitada se já tiver sido gravada.',
        ultimoErro ? ultimoErro.lacunas : []);
    },

    chaveAtual: () => chave,
  };
}

export const MENSAGENS = Object.freeze({
  MovimentoNaoAprovadoOuInativo: 'A movimentação não está aprovada e ativa. Não é possível emitir carta.',
  SemInstantaneo: 'Não há dados históricos da aprovação para esta movimentação.',
  Pendente: 'Dados históricos incompletos. Corrija pelo fluxo da movimentação.',
  SemAcesso: 'Você não tem acesso aos dados salariais desta movimentação.',
  IntegridadeViolada: 'Os dados históricos não conferem com a aprovação. Emissão bloqueada; acione o suporte.',
  DadosInvalidos: 'Revise os dados da emissão.',
  ChaveReutilizada: 'Os dados da emissão mudaram. Confirme novamente.',
});
