// Modelos das cartas, por versão. A versão usada é a gravada no instantâneo da aprovação;
// nunca se troca por outra versão na falta da original.
//
// ATENÇÃO: os textos abaixo são PROVISÓRIOS. Os PDFs oficiais (Mérito.pdf e Promoção.pdf) não
// estavam disponíveis nesta etapa. Enquanto "provisorio" for true, a prévia e a impressão exibem
// a marca "MODELO PROVISÓRIO — SEM VALIDADE". Substitua os parágrafos pelo texto oficial,
// mantenha os campos {entre chaves} e mude "provisorio" para false somente após conferência do RH.
//
// Campos disponíveis (vindos do servidor): colaboradorNome, vigenciaExtenso, vigenciaCompetencia,
// salarioAnterior, salarioAnteriorExtenso, salarioNovo, salarioNovoExtenso, diferenca,
// diferencaExtenso, percentual, cargoAnterior, cargoNovo, aprovacaoExtenso, liderancaNome,
// liderancaCargo, genteCulturaNome, dataEmissaoExtenso.

export const MODELOS = Object.freeze({
  'merito-2027.1': Object.freeze({
    tipo: 'merito',
    provisorio: true,
    titulo: 'Carta de mérito',
    timbre: null, // ex.: 'iasp_/cartas/timbre_ias.png' (web resource de imagem)
    local: 'São Paulo',
    paragrafos: Object.freeze([
      'Prezado(a) {colaboradorNome},',
      '[TEXTO PROVISÓRIO] Comunicamos que, a partir de {vigenciaExtenso}, seu salário passará de ' +
        '{salarioAnterior} ({salarioAnteriorExtenso}) para {salarioNovo} ({salarioNovoExtenso}), ' +
        'correspondente a um reajuste por mérito de {percentual}.',
      '[TEXTO PROVISÓRIO] Substituir pelo texto oficial do modelo de mérito.',
    ]),
  }),
  'promocao-2027.1': Object.freeze({
    tipo: 'promocao',
    provisorio: true,
    titulo: 'Carta de promoção',
    timbre: null,
    local: 'São Paulo',
    paragrafos: Object.freeze([
      'Prezado(a) {colaboradorNome},',
      '[TEXTO PROVISÓRIO] Comunicamos sua promoção do cargo de {cargoAnterior} para o cargo de ' +
        '{cargoNovo}, a partir de {vigenciaExtenso}.',
      '[TEXTO PROVISÓRIO] Seu salário passará de {salarioAnterior} ({salarioAnteriorExtenso}) para ' +
        '{salarioNovo} ({salarioNovoExtenso}), reajuste de {percentual}.',
      '[TEXTO PROVISÓRIO] Substituir pelo texto oficial do modelo de promoção.',
    ]),
  }),
});
