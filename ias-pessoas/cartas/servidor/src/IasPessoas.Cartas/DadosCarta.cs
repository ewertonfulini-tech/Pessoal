using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace IasPessoas.Cartas
{
    public static class TipoMovimento
    {
        public const string Merito = "merito";
        public const string Promocao = "promocao";
    }

    public static class SituacaoInstantaneo
    {
        public const string Completo = "Completo";
        public const string Pendente = "Pendente";
    }

    public static class OrigemInstantaneo
    {
        public const string Aprovacao = "Aprovacao";
        public const string RecuperacaoHistorica = "RecuperacaoHistorica";
    }

    /// <summary>
    /// Instantâneo imutável dos dados de uma movimentação no momento da aprovação.
    /// Campos ausentes ficam nulos e geram lacunas; nunca são preenchidos com dados atuais.
    /// </summary>
    public sealed class DadosCarta
    {
        public const int VersaoConteudo = 1;

        public Guid MovimentacaoId { get; set; }
        public string Tipo { get; set; }
        public string CenarioId { get; set; }
        public string CenarioNome { get; set; }
        public string ColaboradorId { get; set; }
        public string ColaboradorNome { get; set; }
        public DataSomente? Vigencia { get; set; }
        public decimal? SalarioAnterior { get; set; }
        public decimal? SalarioNovo { get; set; }
        /// <summary>Em pontos percentuais: 20 significa 20%.</summary>
        public decimal? Percentual { get; set; }
        public string CargoAnteriorId { get; set; }
        public string CargoAnteriorNome { get; set; }
        public string CargoNovoId { get; set; }
        public string CargoNovoNome { get; set; }
        public DateTime? AprovadoEmUtc { get; set; }
        public string AprovadorId { get; set; }
        public string AprovadorNome { get; set; }
        public string Solicitacao { get; set; }
        public string ModeloVersao { get; set; }
        public string Origem { get; set; }

        /// <summary>
        /// Tolerância entre o salário novo e o calculado pelo percentual: 5 centavos mais o efeito
        /// do arredondamento do percentual a duas casas (quando ele é derivado dos salários).
        /// </summary>
        public const decimal ToleranciaPercentual = 0.05m;

        public static decimal Tolerancia(decimal salarioAnterior)
        {
            return ToleranciaPercentual + salarioAnterior * 0.00005m;
        }

        public IList<string> Lacunas()
        {
            var l = new List<string>();
            if (Tipo != TipoMovimento.Merito && Tipo != TipoMovimento.Promocao) l.Add("Tipo de movimentação não identificado como mérito ou promoção");
            if (Vazio(ColaboradorId)) l.Add("Colaborador");
            if (Vazio(ColaboradorNome)) l.Add("Nome do colaborador na aprovação");
            if (!Vigencia.HasValue) l.Add("Data de vigência");
            if (!SalarioAnterior.HasValue || SalarioAnterior.Value <= 0) l.Add("Salário anterior");
            if (!SalarioNovo.HasValue || SalarioNovo.Value <= 0) l.Add("Novo salário");
            if (!Percentual.HasValue || Percentual.Value <= 0) l.Add("Percentual aprovado");
            if (Tipo == TipoMovimento.Promocao)
            {
                if (Vazio(CargoAnteriorNome)) l.Add("Cargo anterior");
                if (Vazio(CargoNovoNome)) l.Add("Novo cargo");
            }
            if (!AprovadoEmUtc.HasValue) l.Add("Data da aprovação");
            if (Vazio(AprovadorId)) l.Add("Responsável pela aprovação");
            if (Vazio(ModeloVersao)) l.Add("Versão do modelo");

            if (SalarioAnterior > 0 && SalarioNovo > 0 && Percentual > 0)
            {
                var esperado = Math.Round(SalarioAnterior.Value * (1m + Percentual.Value / 100m), 2, MidpointRounding.AwayFromZero);
                if (Math.Abs(esperado - SalarioNovo.Value) > Tolerancia(SalarioAnterior.Value))
                    l.Add("Percentual não corresponde aos salários (esperado " + FormatacaoPtBr.Moeda(esperado) +
                          ", aprovado " + FormatacaoPtBr.Moeda(SalarioNovo.Value) + ")");
            }
            if (SalarioAnterior.HasValue && SalarioNovo.HasValue && SalarioNovo.Value <= SalarioAnterior.Value)
                l.Add("Novo salário não é maior que o anterior");
            return l;
        }

        public string Situacao() { return Lacunas().Count == 0 ? SituacaoInstantaneo.Completo : SituacaoInstantaneo.Pendente; }

        /// <summary>
        /// Serialização canônica (ordem fixa, cultura invariante). É a base do hash e fica gravada
        /// no instantâneo para auditoria. Alterar este formato exige incrementar VersaoConteudo.
        /// </summary>
        public string Canonico()
        {
            var sb = new StringBuilder();
            sb.Append('{');
            Par(sb, "versao", VersaoConteudo.ToString(CultureInfo.InvariantCulture), false, true);
            Par(sb, "movimentacaoId", MovimentacaoId.ToString("D"));
            Par(sb, "tipo", Tipo);
            Par(sb, "cenarioId", CenarioId);
            Par(sb, "cenarioNome", CenarioNome);
            Par(sb, "colaboradorId", ColaboradorId);
            Par(sb, "colaboradorNome", ColaboradorNome);
            Par(sb, "vigencia", Vigencia.HasValue ? Vigencia.Value.ParaIso() : null);
            Par(sb, "salarioAnterior", Dec(SalarioAnterior, 2), true);
            Par(sb, "salarioNovo", Dec(SalarioNovo, 2), true);
            Par(sb, "percentual", Dec(Percentual, 4), true);
            Par(sb, "cargoAnteriorId", CargoAnteriorId);
            Par(sb, "cargoAnteriorNome", CargoAnteriorNome);
            Par(sb, "cargoNovoId", CargoNovoId);
            Par(sb, "cargoNovoNome", CargoNovoNome);
            Par(sb, "aprovadoEmUtc", AprovadoEmUtc.HasValue
                ? DateTime.SpecifyKind(AprovadoEmUtc.Value, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)
                : null);
            Par(sb, "aprovadorId", AprovadorId);
            Par(sb, "aprovadorNome", AprovadorNome);
            Par(sb, "solicitacao", Solicitacao);
            Par(sb, "modeloVersao", ModeloVersao);
            Par(sb, "origem", Origem);
            sb.Append('}');
            return sb.ToString();
        }

        public string Hash()
        {
            using (var sha = SHA256.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(Canonico()));
                var sb = new StringBuilder(64);
                foreach (var b in bytes) sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        private static bool Vazio(string s) { return string.IsNullOrWhiteSpace(s); }

        private static string Dec(decimal? v, int casas)
        {
            if (!v.HasValue) return null;
            return Math.Round(v.Value, casas, MidpointRounding.AwayFromZero)
                .ToString("F" + casas.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        }

        private static void Par(StringBuilder sb, string chave, string valor, bool numero = false, bool primeiro = false)
        {
            if (!primeiro) sb.Append(',');
            sb.Append('"').Append(chave).Append("\":");
            if (valor == null) sb.Append("null");
            else if (numero) sb.Append(valor);
            else Json.EscreverTexto(sb, valor);
        }
    }

    internal static class Json
    {
        public static void EscreverTexto(StringBuilder sb, string valor)
        {
            sb.Append('"');
            foreach (var c in valor)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '<': sb.Append("\\u003c"); break;
                    case '>': sb.Append("\\u003e"); break;
                    case '&': sb.Append("\\u0026"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
