// Página da prévia. Recebe o identificador da movimentação pelo parâmetro "data"
// (convenção de web resource) ou por "?id=". Toda decisão é do servidor.
import { criarApi, criarFluxo, montarCarta, renderizarCarta, ErroCarta, MENSAGENS, validarGuid } from './iasp_cartas.js';

const MESES = ['janeiro', 'fevereiro', 'março', 'abril', 'maio', 'junho', 'julho', 'agosto', 'setembro', 'outubro', 'novembro', 'dezembro'];
// Somente para a PRÉVIA; o texto impresso usa a data formatada pelo servidor.
const dataPrevia = (iso) => {
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso || '');
  return m ? `${Number(m[3])} de ${MESES[Number(m[2]) - 1]} de ${m[1]}` : null;
};
const hojeSaoPaulo = () => new Intl.DateTimeFormat('en-CA', { timeZone: 'America/Sao_Paulo' }).format(new Date());

function urlBase() {
  try {
    const xrm = window.Xrm || (window.parent && window.parent.Xrm);
    if (xrm && xrm.Utility) return xrm.Utility.getGlobalContext().getClientUrl();
  } catch { /* fora do Dataverse */ }
  return window.location.origin;
}

function idDaUrl() {
  const p = new URLSearchParams(window.location.search);
  let v = p.get('id');
  if (!v && p.get('data')) v = new URLSearchParams(decodeURIComponent(p.get('data'))).get('id') || p.get('data');
  return validarGuid(v);
}

const $ = (id) => document.getElementById(id);

function aviso(tipo, texto, lacunas = []) {
  const a = $('aviso');
  a.hidden = false;
  a.className = 'aviso ' + tipo;
  a.replaceChildren(document.createTextNode(texto));
  if (lacunas.length) {
    const ul = document.createElement('ul');
    for (const l of lacunas) { const li = document.createElement('li'); li.textContent = l; ul.append(li); }
    a.append(ul);
  }
}

function mensagemDe(e) {
  if (e instanceof ErroCarta) return [MENSAGENS[e.codigo] ? `${MENSAGENS[e.codigo]}${e.message && e.message !== MENSAGENS[e.codigo] ? ' ' + e.message : ''}` : e.message, e.lacunas || []];
  return ['Erro inesperado. Nada foi impresso.', []];
}

function preencherResumo(d) {
  const linhas = [
    ['Colaborador(a)', d.colaboradorNome],
    ['Tipo', d.tipo === 'promocao' ? 'Promoção' : 'Mérito'],
    ['Vigência', `${d.vigenciaExtenso} (${d.vigenciaCompetencia})`],
    ['Salário anterior', d.salarioAnterior],
    ['Novo salário', d.salarioNovo],
    ['Percentual', d.percentual],
  ];
  if (d.tipo === 'promocao') linhas.push(['Cargo anterior', d.cargoAnterior], ['Novo cargo', d.cargoNovo]);
  linhas.push(['Aprovação', `${d.aprovacaoExtenso} — ${d.aprovadorNome || ''}`], ['Modelo', d.modeloVersao]);
  const dl = $('resumo');
  dl.replaceChildren();
  for (const [k, v] of linhas) {
    const dt = document.createElement('dt'); dt.textContent = k;
    const dd = document.createElement('dd'); dd.textContent = v ?? '';
    dl.append(dt, dd);
  }
}

function lerFormulario() {
  return {
    liderancaNome: $('liderancaNome').value,
    liderancaCargo: $('liderancaCargo').value,
    genteCulturaNome: $('genteCulturaNome').value,
    dataEmissao: $('dataEmissao').value,
  };
}

async function iniciar() {
  const api = criarApi({ urlBase: urlBase() });
  const fluxo = criarFluxo({ api });
  let movimentacaoId;
  let dadosBase;

  const atualizarPrevia = () => {
    document.body.classList.remove('emissao-confirmada');
    const s = lerFormulario();
    const dados = {
      ...dadosBase,
      liderancaNome: s.liderancaNome.trim() || '[nome da liderança]',
      liderancaCargo: s.liderancaCargo.trim() || '[cargo da liderança]',
      genteCulturaNome: s.genteCulturaNome.trim() || '[responsável de Gente e Cultura]',
      dataEmissaoExtenso: dataPrevia(s.dataEmissao) || '[data de emissão]',
    };
    renderizarCarta(document, $('previa'), montarCarta(dados), dados);
  };

  try {
    movimentacaoId = idDaUrl();
    dadosBase = await fluxo.abrir(movimentacaoId);
  } catch (e) {
    $('carregando').hidden = true;
    const [m, l] = mensagemDe(e);
    aviso('erro', m, l);
    return;
  }

  $('titulo').textContent = dadosBase.tipo === 'promocao' ? 'Carta de promoção' : 'Carta de mérito';
  $('carregando').hidden = true;
  $('conteudo').hidden = false;
  $('dataEmissao').value = hojeSaoPaulo();
  preencherResumo(dadosBase);
  atualizarPrevia();
  $('formulario').addEventListener('input', atualizarPrevia);

  $('formulario').addEventListener('submit', async (ev) => {
    ev.preventDefault();
    const botao = $('emitir');
    botao.disabled = true;
    $('aviso').hidden = true;
    try {
      const r = await fluxo.emitir(movimentacaoId, lerFormulario());
      renderizarCarta(document, $('previa'), r.carta, r.dados); // dados confirmados pelo servidor
      document.body.classList.add('emissao-confirmada');
      aviso('ok', r.reaproveitada ? 'Emissão já registrada anteriormente; abrindo impressão.' : 'Emissão registrada; abrindo impressão.');
      window.print();
    } catch (e) {
      document.body.classList.remove('emissao-confirmada');
      const [m, l] = mensagemDe(e);
      aviso('erro', m, l);
    } finally {
      botao.disabled = false;
    }
  });
}

iniciar();
