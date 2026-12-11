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
 * Converte um texto do modelo em segmentos [{texto, negrito}|{campo, valor, negrito}].
 * "**" alterna negrito. Campo ausente ou vazio é erro: nunca se imprime carta com lacuna.
 */
export function montarParagrafo(modelo, dados) {
  if ((modelo.match(/\*\*/g) || []).length % 2 !== 0) {
    throw new ErroCarta('ModeloInvalido', 'Marcação de negrito sem fechamento no modelo.');
  }
  const segmentos = [];
  const re = /\*\*|\{([a-zA-Z]+)\}/g;
  let negrito = false;
  let ultimo = 0;
  let m;
  while ((m = re.exec(modelo)) !== null) {
    if (m.index > ultimo) segmentos.push({ texto: modelo.slice(ultimo, m.index), negrito });
    ultimo = re.lastIndex;
    if (m[0] === '**') { negrito = !negrito; continue; }
    const campo = m[1];
    const valor = dados[campo];
    if (valor === undefined || valor === null || String(valor).trim() === '') {
      throw new ErroCarta('CampoAusente', `Campo "${campo}" sem valor.`, [campo]);
    }
    segmentos.push({ campo, valor: String(valor), negrito });
  }
  if (ultimo < modelo.length) segmentos.push({ texto: modelo.slice(ultimo), negrito });
  return segmentos;
}

export function montarCarta(dados, modelos = MODELOS) {
  const modelo = obterModelo(dados.modeloVersao, modelos);
  if (modelo.tipo !== dados.tipo) {
    throw new ErroCarta('ModeloIncompativel', `Modelo "${dados.modeloVersao}" não corresponde ao tipo "${dados.tipo}".`);
  }
  return {
    modelo,
    data: montarParagrafo(modelo.cabecalhoData, dados),
    blocos: modelo.blocos.map((b) => ({ tipo: b.tipo, segmentos: montarParagrafo(b.texto, dados) })),
    assinaturas: modelo.assinaturas.map((a) => ({
      nome: montarParagrafo(a.nome, dados),
      cargo: montarParagrafo(a.cargo, dados),
    })),
  };
}

function preencher(documento, elemento, segmentos) {
  for (const s of segmentos) {
    // "R$" não se separa do número na quebra de linha.
    const texto = s.texto !== undefined ? s.texto : s.valor.replace(/R\$ /g, 'R$\u00A0');
    let no;
    if (s.negrito) { no = documento.createElement('strong'); no.textContent = texto; }
    else if (s.campo) { no = documento.createElement('span'); no.textContent = texto; }
    else no = documento.createTextNode(texto);
    if (s.campo) {
      no.classList.add('carta-campo');
      no.dataset.campo = s.campo;
    }
    elemento.append(no);
  }
  return elemento;
}

const ELEMENTO_DO_BLOCO = { titulo: 'h1', saudacao: 'p', paragrafo: 'p', destaque: 'p' };

/** Renderiza no DOM usando apenas textContent (sem innerHTML com dados). */
export function renderizarCarta(documento, destino, carta) {
  destino.replaceChildren();
  const el = (tag, classe) => { const e = documento.createElement(tag); if (classe) e.className = classe; return e; };
  const pagina = el('article', `carta-pagina carta-${carta.modelo.layout}` + (carta.modelo.provisorio ? ' carta-provisoria' : ''));
  if (carta.modelo.provisorio) {
    const marca = el('div', 'carta-marca');
    marca.textContent = 'MODELO PROVISÓRIO — SEM VALIDADE';
    pagina.append(marca);
  }

  const cab = el('header', 'carta-cabecalho');
  if (carta.modelo.logo) {
    const img = el('img', 'carta-logo');
    img.src = carta.modelo.logo; // web resource no mesmo caminho da página
    img.alt = 'Instituto Ayrton Senna';
    cab.append(img);
  }
  cab.append(preencher(documento, el('p', 'carta-data'), carta.data));
  pagina.append(cab);

  const corpo = el('section', 'carta-corpo');
  for (const b of carta.blocos) {
    corpo.append(preencher(documento, el(ELEMENTO_DO_BLOCO[b.tipo] || 'p', `carta-${b.tipo}`), b.segmentos));
  }
  pagina.append(corpo);

  const ass = el('footer', 'carta-assinaturas');
  for (const a of carta.assinaturas) {
    const bloco = el('div', 'carta-assinatura');
    bloco.append(
      preencher(documento, el('div', 'carta-assinatura-nome'), a.nome),
      preencher(documento, el('div', 'carta-assinatura-cargo'), a.cargo),
    );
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
      // Valida modelo e campos da aprovação antes de exibir; os de emissão vêm do formulário.
      const provisorios = Object.fromEntries(CAMPOS_EMISSAO.map((c) => [c, '-']));
      montarCarta({ ...provisorios, ...r.dados });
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
