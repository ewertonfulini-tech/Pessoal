using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace IasPessoas.Cartas
{
    /// <summary>
    /// Nomes lógicos do esquema EXISTENTE (movimentação, colaborador, cargo). Não foram conferidos
    /// no DEV; por isso não há valores padrão no código. A configuração é a "configuração não
    /// protegida" das etapas e falta de item obrigatório interrompe a operação (falha fechada).
    /// Exemplo comentado: docs/configuracao-exemplo.json.
    /// </summary>
    [DataContract]
    public sealed class Configuracao
    {
        [DataMember(Name = "movimentacao")] public ConfigMovimentacao Movimentacao { get; set; }
        [DataMember(Name = "colaborador")] public ConfigEntidade Colaborador { get; set; }
        [DataMember(Name = "cargo")] public ConfigEntidade Cargo { get; set; }
        [DataMember(Name = "cenario")] public ConfigEntidade Cenario { get; set; }
        [DataMember(Name = "modelos")] public ConfigModelos Modelos { get; set; }
        /// <summary>"pontos" (20 = 20%) ou "fracao" (0,2 = 20%).</summary>
        [DataMember(Name = "escalaPercentual")] public string EscalaPercentual { get; set; }
        /// <summary>Fuso usado para colunas "Local do usuário". Padrão: America/Sao_Paulo.</summary>
        [DataMember(Name = "fusoNegocio")] public string FusoNegocio { get; set; }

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
                if (Movimentacao.TiposMerito == null) faltas.Add("movimentacao.tiposMerito");
                if (Movimentacao.TiposPromocao == null) faltas.Add("movimentacao.tiposPromocao");
                Exigir(faltas, "movimentacao.colaborador", Movimentacao.Colaborador);
                Exigir(faltas, "movimentacao.salarioAnterior", Movimentacao.SalarioAnterior);
                Exigir(faltas, "movimentacao.salarioNovo", Movimentacao.SalarioNovo);
                Exigir(faltas, "movimentacao.vigencia", Movimentacao.Vigencia);
            }
            if (Colaborador == null) faltas.Add("colaborador");
            else { Exigir(faltas, "colaborador.entidade", Colaborador.Entidade); Exigir(faltas, "colaborador.nome", Colaborador.Nome); }
            if (Cargo == null) faltas.Add("cargo");
            else { Exigir(faltas, "cargo.entidade", Cargo.Entidade); Exigir(faltas, "cargo.nome", Cargo.Nome); }
            if (Modelos == null) faltas.Add("modelos");
            else { Exigir(faltas, "modelos.merito", Modelos.Merito); Exigir(faltas, "modelos.promocao", Modelos.Promocao); }
            if (EscalaPercentual != "pontos" && EscalaPercentual != "fracao") faltas.Add("escalaPercentual (\"pontos\" ou \"fracao\")");
            if (faltas.Count > 0) throw new ErroConfiguracao("Configuração incompleta: " + string.Join(", ", faltas) + ".");
        }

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
        /// <summary>Coluna de escolha com o status da movimentação.</summary>
        [DataMember(Name = "status")] public string Status { get; set; }
        [DataMember(Name = "statusAprovado")] public int[] StatusAprovado { get; set; }
        /// <summary>Coluna de escolha com o tipo.</summary>
        [DataMember(Name = "tipo")] public string Tipo { get; set; }
        [DataMember(Name = "tiposMerito")] public int[] TiposMerito { get; set; }
        [DataMember(Name = "tiposPromocao")] public int[] TiposPromocao { get; set; }
        [DataMember(Name = "colaborador")] public string Colaborador { get; set; }
        [DataMember(Name = "cenario")] public string Cenario { get; set; }
        [DataMember(Name = "vigencia")] public string Vigencia { get; set; }
        [DataMember(Name = "vigenciaSomenteData")] public bool VigenciaSomenteData { get; set; }
        [DataMember(Name = "salarioAnterior")] public string SalarioAnterior { get; set; }
        [DataMember(Name = "salarioNovo")] public string SalarioNovo { get; set; }
        [DataMember(Name = "percentual")] public string Percentual { get; set; }
        [DataMember(Name = "cargoAnterior")] public string CargoAnterior { get; set; }
        [DataMember(Name = "cargoNovo")] public string CargoNovo { get; set; }
        /// <summary>Opcional. Se ausente, usa a data da operação que aprovou.</summary>
        [DataMember(Name = "aprovadoEm")] public string AprovadoEm { get; set; }
        /// <summary>Opcional. Se ausente, usa o usuário que iniciou a operação que aprovou.</summary>
        [DataMember(Name = "aprovadoPor")] public string AprovadoPor { get; set; }
        [DataMember(Name = "solicitacao")] public string Solicitacao { get; set; }

        public IEnumerable<string> Colunas()
        {
            var todas = new[] { Status, Tipo, Colaborador, Cenario, Vigencia, SalarioAnterior, SalarioNovo, Percentual,
                                CargoAnterior, CargoNovo, AprovadoEm, AprovadoPor, Solicitacao, "statecode" };
            foreach (var c in todas) if (!string.IsNullOrWhiteSpace(c)) yield return c;
        }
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
