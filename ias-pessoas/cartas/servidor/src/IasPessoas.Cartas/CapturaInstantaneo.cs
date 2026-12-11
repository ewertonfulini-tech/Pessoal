using System;
using System.Linq;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;

namespace IasPessoas.Cartas
{
    /// <summary>
    /// Monta o instantâneo a partir da imagem pós-operação da movimentação, dentro da transação
    /// da aprovação. Executa com o serviço do sistema para que a captura não dependa do papel de
    /// quem aprovou; quem lê depois passa pelas verificações de acesso do usuário.
    /// </summary>
    public sealed class CapturaInstantaneo
    {
        private readonly Configuracao _cfg;
        private readonly IOrganizationService _sistema;

        public CapturaInstantaneo(Configuracao cfg, IOrganizationService sistema)
        {
            _cfg = cfg;
            _sistema = sistema;
        }

        public bool Aprovada(Entity movimentacao)
        {
            if (movimentacao == null) return false;
            var status = LeituraValores.Opcao(movimentacao, _cfg.Movimentacao.Status);
            var estado = LeituraValores.Opcao(movimentacao, "statecode");
            return status.HasValue && _cfg.Movimentacao.StatusAprovado.Contains(status.Value) && (!estado.HasValue || estado.Value == 0);
        }

        /// <summary>null quando o tipo não é mérito nem promoção (não há carta).</summary>
        public string Tipo(Entity movimentacao)
        {
            var t = LeituraValores.Opcao(movimentacao, _cfg.Movimentacao.Tipo);
            if (!t.HasValue) return null;
            if (_cfg.Movimentacao.TiposMerito.Contains(t.Value)) return TipoMovimento.Merito;
            if (_cfg.Movimentacao.TiposPromocao.Contains(t.Value)) return TipoMovimento.Promocao;
            return null;
        }

        public DadosCarta Montar(Entity pos, Guid iniciadorId, DateTime operacaoUtc)
        {
            var m = _cfg.Movimentacao;
            var d = new DadosCarta
            {
                MovimentacaoId = pos.Id,
                Tipo = Tipo(pos),
                Origem = OrigemInstantaneo.Aprovacao,
                SalarioAnterior = LeituraValores.Decimal(pos, m.SalarioAnterior),
                SalarioNovo = LeituraValores.Decimal(pos, m.SalarioNovo),
                Solicitacao = LeituraValores.Texto(pos, m.Solicitacao),
            };

            var p = LeituraValores.Decimal(pos, m.Percentual);
            if (p.HasValue) d.Percentual = _cfg.EscalaPercentual == "fracao" ? p.Value * 100m : p.Value;

            var vig = LeituraValores.Data(pos, m.Vigencia);
            if (vig.HasValue) d.Vigencia = DataSomente.DeDataverse(vig.Value, m.VigenciaSomenteData, _cfg.Fuso());

            var colab = LeituraValores.Referencia(pos, m.Colaborador);
            if (colab != null)
            {
                d.ColaboradorId = colab.Id.ToString("D");
                d.ColaboradorNome = LeituraValores.NomeDe(_sistema, colab, _cfg.Colaborador.Nome);
            }

            var cen = LeituraValores.Referencia(pos, m.Cenario);
            if (cen != null)
            {
                d.CenarioId = cen.Id.ToString("D");
                if (_cfg.Cenario != null && !string.IsNullOrWhiteSpace(_cfg.Cenario.Nome))
                    d.CenarioNome = LeituraValores.NomeDe(_sistema, cen, _cfg.Cenario.Nome);
            }

            LerCargo(pos, m.CargoAnterior, out var antId, out var antNome);
            LerCargo(pos, m.CargoNovo, out var novoId, out var novoNome);
            d.CargoAnteriorId = antId; d.CargoAnteriorNome = antNome;
            d.CargoNovoId = novoId; d.CargoNovoNome = novoNome;

            // Data e responsável: os gravados pela aprovação; na falta, os fatos desta própria
            // operação de aprovação (não são dados "atuais" do cadastro).
            var em = LeituraValores.Data(pos, m.AprovadoEm);
            d.AprovadoEmUtc = DateTime.SpecifyKind(em ?? operacaoUtc, DateTimeKind.Utc);
            var por = LeituraValores.Referencia(pos, m.AprovadoPor);
            var aprovadorId = por != null ? por.Id : iniciadorId;
            d.AprovadorId = aprovadorId == Guid.Empty ? null : aprovadorId.ToString("D");
            if (aprovadorId != Guid.Empty)
                d.AprovadorNome = LeituraValores.NomeDe(_sistema, new EntityReference("systemuser", aprovadorId), "fullname");

            d.ModeloVersao = d.Tipo == TipoMovimento.Promocao ? _cfg.Modelos.Promocao
                           : d.Tipo == TipoMovimento.Merito ? _cfg.Modelos.Merito : null;
            return d;
        }

        private void LerCargo(Entity pos, string coluna, out string id, out string nome)
        {
            id = null; nome = null;
            var v = LeituraValores.Bruto(pos, coluna);
            if (v is EntityReference)
            {
                var r = (EntityReference)v;
                id = r.Id.ToString("D");
                nome = LeituraValores.NomeDe(_sistema, r, _cfg.Cargo.Nome);
            }
            else if (v is string) nome = (string)v;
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
