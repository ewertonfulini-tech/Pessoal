// Modelos das cartas, por versão. A versão usada é a gravada no instantâneo da aprovação;
// nunca se troca por outra versão na falta da original.
//
// Texto e formatação transcritos dos modelos oficiais (docs/modelos-oficiais/Mérito.pdf e
// Promoção.pdf). Os SHA-256 dos PDFs de origem ficam registrados em "origem".
//
// Marcação do texto: {campo} insere um valor vindo do servidor; **trecho** fica em negrito
// (como no PDF). Tipos de bloco: titulo, saudacao, paragrafo, destaque.
//
// Campos disponíveis: colaboradorNome, vigenciaExtenso, vigenciaCompetencia, salarioAnterior,
// salarioAnteriorExtenso, salarioNovo, salarioNovoExtenso, diferenca, diferencaExtenso,
// percentual, cargoAnterior, cargoNovo, aprovacaoExtenso, liderancaNome, liderancaCargo,
// genteCulturaNome, dataEmissaoExtenso.
//
// Correspondência com os marcadores do PDF:
//   [nome] → {colaboradorNome}         [XX%] → {percentual}           [mês/ano] → {vigenciaCompetencia}
//   R$ [valor] → {salarioNovo}          [valor por extenso] → {salarioNovoExtenso}
//   [data] → {vigenciaExtenso}          [novo cargo] → {cargoNovo}
//   [dia] de [mês] de [ano] → {dataEmissaoExtenso}

const comum = {
  provisorio: false,
  logo: 'iasp_cartas_logo_ias.png',
  cabecalhoData: 'São Paulo, {dataEmissaoExtenso}.',
  assinaturas: Object.freeze([
    Object.freeze({ nome: '{liderancaNome}', cargo: '{liderancaCargo}' }),
    Object.freeze({ nome: '{genteCulturaNome}', cargo: 'Gente e Cultura' }),
  ]),
};

export const MODELOS = Object.freeze({
  'merito-2027.1': Object.freeze({
    ...comum,
    tipo: 'merito',
    origem: 'Mérito.pdf sha256:7e8045323029da96a089c2faf81a70419ef921447e1ebfc2b7acd1fb1b547aa9',
    layout: 'merito',
    blocos: Object.freeze([
      { tipo: 'titulo', texto: 'Reconhecimento por mérito' },
      { tipo: 'saudacao', texto: 'Olá, {colaboradorNome}!' },
      { tipo: 'paragrafo', texto: 'Reconhecer quem contribui para os resultados do Instituto Ayrton Senna é também valorizar as pessoas que tornam nossa missão possível.' },
      { tipo: 'paragrafo', texto: 'Sua dedicação, a qualidade das suas entregas e o compromisso com nossos valores fazem a diferença. Em reconhecimento à sua contribuição, você receberá um aumento salarial por mérito de **{percentual}**, a partir de **{vigenciaCompetencia}**. Seu salário mensal bruto passará a ser de **{salarioNovo}** ({salarioNovoExtenso}).' },
      { tipo: 'paragrafo', texto: 'Agradecemos pelo seu trabalho e pela parceria na construção de uma educação que amplia oportunidades para crianças e jovens.' },
      { tipo: 'destaque', texto: 'Parabéns por essa conquista!' },
    ].map(Object.freeze)),
  }),
  'promocao-2027.1': Object.freeze({
    ...comum,
    tipo: 'promocao',
    origem: 'Promoção.pdf sha256:13284b5c1188a30c9a52c4cd29b6083874cad20f6e08ccf88128c9e2a5ee933e',
    layout: 'promocao',
    blocos: Object.freeze([
      { tipo: 'titulo', texto: 'Uma nova etapa na sua trajetória' },
      { tipo: 'saudacao', texto: 'Olá, {colaboradorNome}!' },
      { tipo: 'paragrafo', texto: 'É uma alegria reconhecer seu crescimento no Instituto Ayrton Senna!' },
      { tipo: 'paragrafo', texto: 'Sua contribuição, a qualidade das suas entregas e o compromisso com nossos valores nos dão confiança para este próximo passo: **a partir de {vigenciaExtenso}, você assumirá o cargo de {cargoNovo}.**' },
      { tipo: 'paragrafo', texto: 'Essa promoção reconhece sua trajetória e nossa confiança na sua capacidade de assumir novas responsabilidades e ampliar sua contribuição para a missão do Instituto.' },
      { tipo: 'paragrafo', texto: 'Com a promoção, seu salário terá um **aumento de {percentual}**, passando a **{salarioNovo} brutos mensais** ({salarioNovoExtenso}), a partir da mesma data.' },
      { tipo: 'destaque', texto: 'Parabéns por essa conquista!' },
      { tipo: 'paragrafo', texto: 'Conte com sua liderança e com Gente e Cultura para apoiar seu desenvolvimento nesta nova etapa.' },
    ].map(Object.freeze)),
  }),
});
