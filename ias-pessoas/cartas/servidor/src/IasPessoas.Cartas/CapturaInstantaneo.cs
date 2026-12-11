using System;
using System.Linq;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;

namespace IasPessoas.Cartas
{
    /// <summary>
    /// Regras sobre a movimentação existente e conversão entre DadosCarta e o registro do
    /// instantâneo. A montagem dos dados na aprovação fica em RegistroDadosCarta.
    /// </summary>
    public sealed class CapturaInstantaneo
    {
        private readonly Configuracao _cfg;

        public CapturaInstantaneo(Configuracao cfg)
        {
            _cfg = cfg;
        }

        public bool Aprovada(Entity movimentacao)
        {
            if (movimentacao == null) return false;
            var status = LeituraValores.Rotulo(movimentacao, _cfg.Movimentacao.Status);
            var estado = LeituraValores.Opcao(movimentacao, "statecode");
            return status != null && Contem(_cfg.Movimentacao.StatusAprovado, status) && (!estado.HasValue || estado.Value == 0);
        }

        /// <summary>null quando o tipo não é mérito nem promoção (não há carta).</summary>
        public string Tipo(Entity movimentacao)
        {
            var t = LeituraValores.Rotulo(movimentacao, _cfg.Movimentacao.Tipo);
            if (t == null) return null;
            if (Contem(_cfg.Movimentacao.TiposMerito, t)) return TipoMovimento.Merito;
            if (Contem(_cfg.Movimentacao.TiposPromocao, t)) return TipoMovimento.Promocao;
            return null;
        }

        private static bool Contem(string[] valores, string v)
        {
            var n = v.Normalize(System.Text.NormalizationForm.FormC);
            return valores.Any(x => x != null && string.Equals(x.Trim().Normalize(System.Text.NormalizationForm.FormC), n, StringComparison.OrdinalIgnoreCase));
        }

        public static Entity ParaEntidade(DadosCarta d, string entidadeMovimentacao)
        {
            var e = new Entity(Esquema.Instantaneo.Entidade);
            e[Esquema.Instantaneo.Nome] = Titulo(d);
            e[Esquema.Instantaneo.Movimentacao] = new EntityReference(entidadeMovimentacao, d.MovimentacaoId);
            e[Esquema.Instantaneo.Tipo] = d.Tipo;
            e[Esquema.Instantaneo.CenarioId] = d.CenarioId;
            e[Esquema.Instantaneo.CenarioNome] = d.CenarioNome;
            e[Esquema.Instantaneo.ColaboradorId] = d.ColaboradorId;
            e[Esquema.Instantaneo.ColaboradorNome] = d.ColaboradorNome;
            e[Esquema.Instantaneo.Vigencia] = d.Vigencia.HasValue ? (object)d.Vigencia.Value.ParaDataverse() : null;
            e[Esquema.Instantaneo.SalarioAnterior] = d.SalarioAnterior;
            e[Esquema.Instantaneo.SalarioNovo] = d.SalarioNovo;
            e[Esquema.Instantaneo.Percentual] = d.Percentual;
            e[Esquema.Instantaneo.CargoAnteriorId] = d.CargoAnteriorId;
            e[Esquema.Instantaneo.CargoAnteriorNome] = d.CargoAnteriorNome;
            e[Esquema.Instantaneo.CargoNovoId] = d.CargoNovoId;
            e[Esquema.Instantaneo.CargoNovoNome] = d.CargoNovoNome;
            e[Esquema.Instantaneo.AprovadoEm] = d.AprovadoEmUtc;
            e[Esquema.Instantaneo.AprovadorId] = d.AprovadorId;
            e[Esquema.Instantaneo.AprovadorNome] = d.AprovadorNome;
            e[Esquema.Instantaneo.Solicitacao] = d.Solicitacao;
            e[Esquema.Instantaneo.ModeloVersao] = d.ModeloVersao;
            e[Esquema.Instantaneo.Origem] = d.Origem;
            var lacunas = d.Lacunas();
            e[Esquema.Instantaneo.Situacao] = lacunas.Count == 0 ? SituacaoInstantaneo.Completo : SituacaoInstantaneo.Pendente;
            e[Esquema.Instantaneo.Lacunas] = lacunas.Count == 0 ? null : string.Join("\n", lacunas);
            e[Esquema.Instantaneo.Conteudo] = d.Canonico();
            e[Esquema.Instantaneo.Hash] = d.Hash();
            return e;
        }

        public static DadosCarta DeEntidade(Entity e)
        {
            var mov = e.GetAttributeValue<EntityReference>(Esquema.Instantaneo.Movimentacao);
            var vig = e.GetAttributeValue<DateTime?>(Esquema.Instantaneo.Vigencia);
            var em = e.GetAttributeValue<DateTime?>(Esquema.Instantaneo.AprovadoEm);
            return new DadosCarta
            {
                MovimentacaoId = mov != null ? mov.Id : Guid.Empty,
                Tipo = e.GetAttributeValue<string>(Esquema.Instantaneo.Tipo),
                CenarioId = e.GetAttributeValue<string>(Esquema.Instantaneo.CenarioId),
                CenarioNome = e.GetAttributeValue<string>(Esquema.Instantaneo.CenarioNome),
                ColaboradorId = e.GetAttributeValue<string>(Esquema.Instantaneo.ColaboradorId),
                ColaboradorNome = e.GetAttributeValue<string>(Esquema.Instantaneo.ColaboradorNome),
                Vigencia = vig.HasValue ? new DataSomente(vig.Value.Year, vig.Value.Month, vig.Value.Day) : (DataSomente?)null,
                SalarioAnterior = e.GetAttributeValue<decimal?>(Esquema.Instantaneo.SalarioAnterior),
                SalarioNovo = e.GetAttributeValue<decimal?>(Esquema.Instantaneo.SalarioNovo),
                Percentual = e.GetAttributeValue<decimal?>(Esquema.Instantaneo.Percentual),
                CargoAnteriorId = e.GetAttributeValue<string>(Esquema.Instantaneo.CargoAnteriorId),
                CargoAnteriorNome = e.GetAttributeValue<string>(Esquema.Instantaneo.CargoAnteriorNome),
                CargoNovoId = e.GetAttributeValue<string>(Esquema.Instantaneo.CargoNovoId),
                CargoNovoNome = e.GetAttributeValue<string>(Esquema.Instantaneo.CargoNovoNome),
                AprovadoEmUtc = em.HasValue ? DateTime.SpecifyKind(em.Value, DateTimeKind.Utc) : (DateTime?)null,
                AprovadorId = e.GetAttributeValue<string>(Esquema.Instantaneo.AprovadorId),
                AprovadorNome = e.GetAttributeValue<string>(Esquema.Instantaneo.AprovadorNome),
                Solicitacao = e.GetAttributeValue<string>(Esquema.Instantaneo.Solicitacao),
                ModeloVersao = e.GetAttributeValue<string>(Esquema.Instantaneo.ModeloVersao),
                Origem = e.GetAttributeValue<string>(Esquema.Instantaneo.Origem),
            };
        }

        public static Entity BuscarPorMovimentacao(IOrganizationService servico, Guid movimentacaoId, ColumnSet colunas)
        {
            var q = new QueryExpression(Esquema.Instantaneo.Entidade) { ColumnSet = colunas, TopCount = 2 };
            q.Criteria.AddCondition(Esquema.Instantaneo.Movimentacao, ConditionOperator.Equal, movimentacaoId);
            var r = servico.RetrieveMultiple(q).Entities;
            if (r.Count > 1) throw new InvalidPluginExecutionException("Mais de um instantâneo para a mesma movimentação; verifique a chave alternativa.");
            return r.Count == 1 ? r[0] : null;
        }

        private static string Titulo(DadosCarta d)
        {
            var nome = d.ColaboradorNome ?? "(sem nome)";
            var t = (d.Tipo == TipoMovimento.Promocao ? "Promoção" : "Mérito") + " — " + nome +
                    (d.Vigencia.HasValue ? " — " + FormatacaoPtBr.Competencia(d.Vigencia.Value) : "");
            return t.Length > 100 ? t.Substring(0, 100) : t;
        }
    }
}
