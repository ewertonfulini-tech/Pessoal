using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace IasPessoas.Cartas
{
    /// <summary>
    /// Nomes lógicos do esquema existente do IAS Pessoas (conferidos no DEV em 11/12/2026, ver
    /// docs/levantamento-dev-20261211.md). Vêm da variável de ambiente iasp_CartasConfiguracao;
    /// falta de item obrigatório interrompe a operação (falha fechada).
    /// Exemplo: docs/configuracao-exemplo.json.
    /// </summary>
    [DataContract]
    public sealed class Configuracao
    {
        [DataMember(Name = "movimentacao")] public ConfigMovimentacao Movimentacao { get; set; }
        [DataMember(Name = "colaborador")] public ConfigColaborador Colaborador { get; set; }
        [DataMember(Name = "cenario")] public ConfigEntidade Cenario { get; set; }
        [DataMember(Name = "politica")] public ConfigPolitica Politica { get; set; }
        [DataMember(Name = "modelos")] public ConfigModelos Modelos { get; set; }
        /// <summary>"pontos" (20 = 20%) ou "fracao" (0,2 = 20%).</summary>
        [DataMember(Name = "escalaPercentual")] public string EscalaPercentual { get; set; }
        /// <summary>Fuso usado para datas de aprovação e emissão. Padrão: America/Sao_Paulo.</summary>
        [DataMember(Name = "fusoNegocio")] public string FusoNegocio { get; set; }
        /// <summary>
        /// Prazo máximo, em minutos, entre a aprovação registrada na verba e o registro dos dados
        /// da carta. Padrão 15. O registro roda na mesma transação da aprovação.
        /// </summary>
        [DataMember(Name = "janelaRegistroMinutos")] public int? JanelaRegistroMinutos { get; set; }

        public static Configuracao Ler(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new ErroConfiguracao("Configuração da etapa ausente.");
            Configuracao c;
            try
            {
                var s = new DataContractJsonSerializer(typeof(Configuracao));
                using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                    c = (Configuracao)s.ReadObject(ms);
            }
            catch (Exception e) when (e is SerializationException || e is InvalidCastException)
            {
                throw new ErroConfiguracao("Configuração da etapa não é um JSON válido: " + e.Message);
            }
            c.Validar();
            return c;
        }

        public void Validar()
        {
            var faltas = new List<string>();
            if (Movimentacao == null) faltas.Add("movimentacao");
            else
            {
                Exigir(faltas, "movimentacao.entidade", Movimentacao.Entidade);
                Exigir(faltas, "movimentacao.status", Movimentacao.Status);
                if (Movimentacao.StatusAprovado == null || Movimentacao.StatusAprovado.Length == 0) faltas.Add("movimentacao.statusAprovado");
                Exigir(faltas, "movimentacao.tipo", Movimentacao.Tipo);
                if (Movimentacao.TiposMerito == null || Movimentacao.TiposMerito.Length == 0) faltas.Add("movimentacao.tiposMerito");
                if (Movimentacao.TiposPromocao == null || Movimentacao.TiposPromocao.Length == 0) faltas.Add("movimentacao.tiposPromocao");
                Exigir(faltas, "movimentacao.colaborador", Movimentacao.Colaborador);
                Exigir(faltas, "movimentacao.vigencia", Movimentacao.Vigencia);
                Exigir(faltas, "movimentacao.percentual", Movimentacao.Percentual);
                Exigir(faltas, "movimentacao.salarioNovo", Movimentacao.SalarioNovo);
                Exigir(faltas, "movimentacao.valorAbsoluto", Movimentacao.ValorAbsoluto);
                Exigir(faltas, "movimentacao.cargoNovo", Movimentacao.CargoNovo);
            }
            if (Colaborador == null) faltas.Add("colaborador");
            else { Exigir(faltas, "colaborador.entidade", Colaborador.Entidade); Exigir(faltas, "colaborador.nome", Colaborador.Nome); }
            if (Politica == null) faltas.Add("politica");
            else { Exigir(faltas, "politica.entidade", Politica.Entidade); Exigir(faltas, "politica.conteudo", Politica.Conteudo); }
            if (Modelos == null) faltas.Add("modelos");
            else { Exigir(faltas, "modelos.merito", Modelos.Merito); Exigir(faltas, "modelos.promocao", Modelos.Promocao); }
            if (EscalaPercentual != "pontos" && EscalaPercentual != "fracao") faltas.Add("escalaPercentual (\"pontos\" ou \"fracao\")");
            if (JanelaRegistroMinutos.HasValue && (JanelaRegistroMinutos.Value < 1 || JanelaRegistroMinutos.Value > 60)) faltas.Add("janelaRegistroMinutos (1 a 60)");
            if (faltas.Count > 0) throw new ErroConfiguracao("Configuração incompleta: " + string.Join(", ", faltas) + ".");
        }

        public TimeSpan JanelaRegistro() { return TimeSpan.FromMinutes(JanelaRegistroMinutos ?? 15); }

        public TimeZoneInfo Fuso()
        {
            var id = string.IsNullOrWhiteSpace(FusoNegocio) ? "America/Sao_Paulo" : FusoNegocio;
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException)
            {
                // O sandbox do Dataverse roda em Windows, que usa identificadores próprios.
                if (id == "America/Sao_Paulo") return TimeZoneInfo.FindSystemTimeZoneById("E. South America Standard Time");
                throw;
            }
        }

        private static void Exigir(List<string> faltas, string nome, string valor)
        {
            if (string.IsNullOrWhiteSpace(valor)) faltas.Add(nome);
        }
    }

    [DataContract]
    public sealed class ConfigMovimentacao
    {
        [DataMember(Name = "entidade")] public string Entidade { get; set; }
        /// <summary>Coluna da situação (texto no IAS Pessoas; coluna de escolha também é aceita).</summary>
        [DataMember(Name = "status")] public string Status { get; set; }
        /// <summary>Valores que significam "aprovada" (texto do rótulo ou número da opção).</summary>
        [DataMember(Name = "statusAprovado")] public string[] StatusAprovado { get; set; }
        [DataMember(Name = "tipo")] public string Tipo { get; set; }
        [DataMember(Name = "tiposMerito")] public string[] TiposMerito { get; set; }
        [DataMember(Name = "tiposPromocao")] public string[] TiposPromocao { get; set; }
        [DataMember(Name = "colaborador")] public string Colaborador { get; set; }
        [DataMember(Name = "cenario")] public string Cenario { get; set; }
        [DataMember(Name = "vigencia")] public string Vigencia { get; set; }
        /// <summary>
        /// true: usar a data como gravada (parte de data em UTC). É o caso de colunas "Somente data"
        /// e de iasp_competencia, gravada como 00:00 UTC do mês pretendido.
        /// false: converter o instante para o fuso do negócio.
        /// </summary>
        [DataMember(Name = "vigenciaSomenteData")] public bool VigenciaSomenteData { get; set; }
        [DataMember(Name = "percentual")] public string Percentual { get; set; }
        /// <summary>Novo salário explícito (opcional na movimentação).</summary>
        [DataMember(Name = "salarioNovo")] public string SalarioNovo { get; set; }
        /// <summary>Aumento em valor (opcional na movimentação).</summary>
        [DataMember(Name = "valorAbsoluto")] public string ValorAbsoluto { get; set; }
        [DataMember(Name = "cargoNovo")] public string CargoNovo { get; set; }

        public string[] Colunas()
        {
            var l = new List<string>();
            foreach (var c in new[] { Status, Tipo, Colaborador, Cenario, Vigencia, Percentual, SalarioNovo, ValorAbsoluto, CargoNovo, "statecode" })
                if (!string.IsNullOrWhiteSpace(c)) l.Add(c);
            return l.ToArray();
        }
    }

    [DataContract]
    public sealed class ConfigColaborador
    {
        [DataMember(Name = "entidade")] public string Entidade { get; set; }
        [DataMember(Name = "nome")] public string Nome { get; set; }
        /// <summary>Opcional: salário de referência; o salário anterior não pode ser menor que ele.</summary>
        [DataMember(Name = "salarioReferencia")] public string SalarioReferencia { get; set; }
    }

    [DataContract]
    public sealed class ConfigPolitica
    {
        /// <summary>Tabela da política anual de mérito (verba congelada).</summary>
        [DataMember(Name = "entidade")] public string Entidade { get; set; }
        /// <summary>Coluna com o JSON congelado (ledger e reversals).</summary>
        [DataMember(Name = "conteudo")] public string Conteudo { get; set; }
    }

    [DataContract]
    public sealed class ConfigEntidade
    {
        [DataMember(Name = "entidade")] public string Entidade { get; set; }
        [DataMember(Name = "nome")] public string Nome { get; set; }
    }

    [DataContract]
    public sealed class ConfigModelos
    {
        [DataMember(Name = "merito")] public string Merito { get; set; }
        [DataMember(Name = "promocao")] public string Promocao { get; set; }
    }

    public sealed class ErroConfiguracao : Exception
    {
        public ErroConfiguracao(string mensagem) : base(mensagem) { }
    }

    /// <summary>Tabelas e colunas NOVAS desta funcionalidade (definição em docs/esquema-cartas.md).</summary>
    public static class Esquema
    {
        public const string MarcadorOrigem = "iasp_cartas_origem";

        public static class Instantaneo
        {
            public const string Entidade = "iasp_cartainstantaneo";
            public const string Id = "iasp_cartainstantaneoid";
            public const string Nome = "iasp_name";
            public const string Movimentacao = "iasp_movimentacaoid";
            public const string Tipo = "iasp_tipo";
            public const string CenarioId = "iasp_cenarioref";
            public const string CenarioNome = "iasp_cenarionome";
            public const string ColaboradorId = "iasp_colaboradorref";
            public const string ColaboradorNome = "iasp_colaboradornome";
            public const string Vigencia = "iasp_vigencia";
            public const string SalarioAnterior = "iasp_salarioanterior";
            public const string SalarioNovo = "iasp_salarionovo";
            public const string Percentual = "iasp_percentual";
            public const string CargoAnteriorId = "iasp_cargoanteriorref";
            public const string CargoAnteriorNome = "iasp_cargoanteriornome";
            public const string CargoNovoId = "iasp_cargonovoref";
            public const string CargoNovoNome = "iasp_cargonovonome";
            public const string AprovadoEm = "iasp_aprovadoem";
            public const string AprovadorId = "iasp_aprovadorref";
            public const string AprovadorNome = "iasp_aprovadornome";
            public const string Solicitacao = "iasp_solicitacao";
            public const string ModeloVersao = "iasp_modeloversao";
            public const string Origem = "iasp_origem";
            public const string Situacao = "iasp_situacao";
            public const string Lacunas = "iasp_lacunas";
            public const string Conteudo = "iasp_conteudo";
            public const string Hash = "iasp_hash";
            /// <summary>Chave alternativa: iasp_movimentacaoid.</summary>
            public const string ChaveAlternativa = "iasp_chave_movimentacao";
        }

        public static class Emissao
        {
            public const string Entidade = "iasp_cartaemissao";
            public const string Id = "iasp_cartaemissaoid";
            public const string Nome = "iasp_name";
            public const string Instantaneo = "iasp_instantaneoid";
            public const string ChaveIdempotencia = "iasp_chaveidempotencia";
            public const string LiderancaNome = "iasp_liderancanome";
            public const string LiderancaCargo = "iasp_liderancacargo";
            public const string GenteCulturaNome = "iasp_gentecultura";
            public const string DataEmissao = "iasp_dataemissao";
            public const string ModeloVersao = "iasp_modeloversao";
            public const string HashInstantaneo = "iasp_hashinstantaneo";
            public const string Situacao = "iasp_situacao";
            /// <summary>Quem emitiu (a gravação é feita pelo sistema, por isso createdby é SYSTEM).</summary>
            public const string EmissorId = "iasp_emissorref";
            public const string EmissorNome = "iasp_emissornome";
            /// <summary>Chave alternativa: iasp_chaveidempotencia.</summary>
            public const string ChaveAlternativa = "iasp_chave_idempotencia";
        }
    }

    public static class SituacaoEmissao
    {
        public const string Emitida = "Emitida";
        public const string MovimentoCanceladoPosteriormente = "MovimentoCanceladoPosteriormente";
    }
}
