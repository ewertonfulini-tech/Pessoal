using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;

namespace IasPessoas.Cartas
{
    /// <summary>Entrada da Custom API iasp_RegistrarDadosCarta.</summary>
    public sealed class EntradaRegistro
    {
        public Guid PoliticaId { get; set; }
        public Guid MovimentacaoId { get; set; }
        /// <summary>RequestId enviado a iasp_AprovarMovimentoMerito na mesma transação.</summary>
        public Guid SolicitacaoId { get; set; }
        /// <summary>Salário contratual na competência, sem o movimento (conferido na aprovação).</summary>
        public decimal? SalarioAnterior { get; set; }
        /// <summary>Salário contratual na competência, com o movimento.</summary>
        public decimal? SalarioNovo { get; set; }
        /// <summary>Cargo na competência antes do movimento (obrigatório para promoção).</summary>
        public string CargoAnterior { get; set; }
    }

    public sealed class ResultadoRegistro
    {
        public string Codigo { get; set; }
        public Guid? InstantaneoId { get; set; }
        public string Situacao { get; set; }

        public string ParaJson()
        {
            var sb = new StringBuilder("{\"codigo\":");
            Json.EscreverTexto(sb, Codigo);
            sb.Append(",\"instantaneoId\":");
            if (InstantaneoId.HasValue) Json.EscreverTexto(sb, InstantaneoId.Value.ToString("D")); else sb.Append("null");
            sb.Append(",\"situacao\":");
            if (Situacao == null) sb.Append("null"); else Json.EscreverTexto(sb, Situacao);
            sb.Append('}');
            return sb.ToString();
        }
    }

    /// <summary>
    /// Registra o instantâneo da carta na MESMA transação da aprovação (lote OData com
    /// iasp_AprovarMovimentoMerito). Os salários vêm da conferência exibida a quem aprovou; o
    /// restante (nome, vigência, tipo, cargo novo, aprovador, data) vem do servidor.
    /// Qualquer incoerência lança exceção: a transação inteira é desfeita, inclusive a aprovação,
    /// para nunca existir carta com dados diferentes dos aprovados.
    /// </summary>
    public sealed class RegistroDadosCarta
    {
        public const string CodigoRegistrado = "Registrado";
        public const string CodigoSemCarta = "TipoSemCarta";
        private const decimal SalarioMaximo = 100000000m;

        private readonly Configuracao _cfg;
        private readonly IOrganizationService _sistema;
        private readonly Func<DateTime> _agoraUtc;

        public RegistroDadosCarta(Configuracao cfg, IOrganizationService sistema, Func<DateTime> agoraUtc)
        {
            _cfg = cfg; _sistema = sistema; _agoraUtc = agoraUtc;
        }

        public ResultadoRegistro Registrar(EntradaRegistro e, Guid chamadorId, Action marcarOrigem)
        {
            if (e == null || e.PoliticaId == Guid.Empty || e.MovimentacaoId == Guid.Empty || e.SolicitacaoId == Guid.Empty)
                throw Recusa("identificações da política, da movimentação e da solicitação são obrigatórias.");
            var anterior = Valor(e.SalarioAnterior, "salário anterior");
            var novo = Valor(e.SalarioNovo, "novo salário");
            if (novo <= anterior) throw Recusa("o novo salário precisa ser maior que o anterior.");

            // 1. Movimentação: aprovada e ativa (a aprovação desta transação já está visível).
            var m = _cfg.Movimentacao;
            var mov = _sistema.Retrieve(m.Entidade, e.MovimentacaoId, new ColumnSet(m.Colunas()));
            var captura = new CapturaInstantaneo(_cfg);
            if (!captura.Aprovada(mov)) throw Recusa("a movimentação não está aprovada e ativa.");
            var tipo = captura.Tipo(mov);
            if (tipo == null) return new ResultadoRegistro { Codigo = CodigoSemCarta };

            if (CapturaInstantaneo.BuscarPorMovimentacao(_sistema, e.MovimentacaoId, new ColumnSet(Esquema.Instantaneo.Id)) != null)
                throw Recusa("já existem dados de carta para esta movimentação. Para outro valor, crie uma nova movimentação.");

            // 2. Registro da aprovação na verba congelada: mesma solicitação, mesmo usuário, recente.
            var aprovacao = LancamentoDaAprovacao(e, chamadorId);

            // 3. Coerência dos salários com o que está gravado na movimentação.
            var percentualMov = LeituraValores.Decimal(mov, m.Percentual);
            if (percentualMov.HasValue && _cfg.EscalaPercentual == "fracao") percentualMov = percentualMov.Value * 100m;
            var salarioMov = LeituraValores.Decimal(mov, m.SalarioNovo);
            var valorMov = LeituraValores.Decimal(mov, m.ValorAbsoluto);
            decimal percentual;
            if (salarioMov.HasValue && salarioMov.Value > 0)
            {
                if (Math.Abs(salarioMov.Value - novo) > 0.01m) throw Recusa("o novo salário difere do gravado na movimentação.");
                percentual = Derivado(anterior, novo);
            }
            else if (percentualMov.HasValue && percentualMov.Value > 0)
            {
                var esperado = anterior * (1m + percentualMov.Value / 100m);
                if (Math.Abs(esperado - novo) > DadosCarta.ToleranciaPercentual)
                    throw Recusa("o novo salário não corresponde ao percentual da movimentação.");
                percentual = percentualMov.Value;
            }
            else if (valorMov.HasValue && valorMov.Value > 0)
            {
                if (Math.Abs(anterior + valorMov.Value - novo) > 0.01m) throw Recusa("o novo salário não corresponde ao aumento em valor da movimentação.");
                percentual = Derivado(anterior, novo);
            }
            else throw Recusa("a movimentação não informa percentual, valor ou novo salário.");

            // 4. Colaborador (nome do momento da aprovação) e salário de referência.
            var colab = LeituraValores.Referencia(mov, m.Colaborador);
            if (colab == null) throw Recusa("movimentação sem colaborador.");
            var colunasPessoa = new ColumnSet(_cfg.Colaborador.Nome);
            if (!string.IsNullOrWhiteSpace(_cfg.Colaborador.SalarioReferencia)) colunasPessoa.AddColumn(_cfg.Colaborador.SalarioReferencia);
            var pessoa = _sistema.Retrieve(colab.LogicalName, colab.Id, colunasPessoa);
            if (!string.IsNullOrWhiteSpace(_cfg.Colaborador.SalarioReferencia))
            {
                var referencia = LeituraValores.Decimal(pessoa, _cfg.Colaborador.SalarioReferencia);
                if (referencia.HasValue && anterior < referencia.Value - 0.01m)
                    throw Recusa("o salário anterior é menor que o salário de referência do cadastro.");
            }

            var d = new DadosCarta
            {
                MovimentacaoId = e.MovimentacaoId,
                Tipo = tipo,
                Origem = OrigemInstantaneo.Aprovacao,
                ColaboradorId = colab.Id.ToString("D"),
                ColaboradorNome = Normalizar(LeituraValores.Texto(pessoa, _cfg.Colaborador.Nome)),
                SalarioAnterior = anterior,
                SalarioNovo = novo,
                Percentual = percentual,
                AprovadoEmUtc = aprovacao.Item2,
                AprovadorId = aprovacao.Item1.ToString("D"),
                AprovadorNome = LeituraValores.NomeDe(_sistema, new EntityReference("systemuser", aprovacao.Item1), "fullname"),
                Solicitacao = e.SolicitacaoId.ToString("D"),
                ModeloVersao = tipo == TipoMovimento.Promocao ? _cfg.Modelos.Promocao : _cfg.Modelos.Merito,
            };

            var vig = LeituraValores.Data(mov, m.Vigencia);
            if (vig.HasValue) d.Vigencia = DataSomente.DeDataverse(vig.Value, m.VigenciaSomenteData, _cfg.Fuso());

            var cen = LeituraValores.Referencia(mov, m.Cenario);
            if (cen != null)
            {
                d.CenarioId = cen.Id.ToString("D");
                if (_cfg.Cenario != null && !string.IsNullOrWhiteSpace(_cfg.Cenario.Nome))
                    d.CenarioNome = LeituraValores.NomeDe(_sistema, cen, _cfg.Cenario.Nome);
            }

            if (tipo == TipoMovimento.Promocao)
            {
                // Cargo novo: o gravado na movimentação. Cargo anterior: o da competência,
                // conferido na aprovação. Sem ele, a carta fica pendente (não usa o cargo atual).
                d.CargoNovoNome = Normalizar(LeituraValores.Texto(mov, m.CargoNovo));
                d.CargoAnteriorNome = Normalizar(e.CargoAnterior);
                if (d.CargoAnteriorNome != null && d.CargoAnteriorNome.Length > 200) throw Recusa("cargo anterior excede 200 caracteres.");
            }

            marcarOrigem();
            var id = _sistema.Create(CapturaInstantaneo.ParaEntidade(d, m.Entidade));
            return new ResultadoRegistro { Codigo = CodigoRegistrado, InstantaneoId = id, Situacao = d.Situacao() };
        }

        private Tuple<Guid, DateTime> LancamentoDaAprovacao(EntradaRegistro e, Guid chamadorId)
        {
            var p = _cfg.Politica;
            var politica = _sistema.Retrieve(p.Entidade, e.PoliticaId, new ColumnSet(p.Conteudo, "statecode"));
            var estado = LeituraValores.Opcao(politica, "statecode");
            if (estado.HasValue && estado.Value != 0) throw Recusa("política de mérito inativa.");
            var doc = ConteudoPolitica.Ler(LeituraValores.Texto(politica, p.Conteudo));

            var lancamentos = (doc.Ledger ?? new LancamentoPolitica[0]).Where(l => Igual(l.MovementId, e.MovimentacaoId)).ToList();
            if (lancamentos.Count != 1) throw Recusa("aprovação não encontrada no registro da verba.");
            var l0 = lancamentos[0];
            if (!Igual(l0.RequestId, e.SolicitacaoId)) throw Recusa("a solicitação não corresponde à aprovação registrada.");
            if ((doc.Reversals ?? new LancamentoPolitica[0]).Any(r => Igual(r.MovementId, e.MovimentacaoId)))
                throw Recusa("a aprovação desta movimentação foi cancelada.");

            Guid aprovador;
            if (!Guid.TryParse(l0.ApprovedBy, out aprovador) || aprovador != chamadorId)
                throw Recusa("os dados da carta só podem ser registrados por quem aprovou.");
            DateTime em;
            if (!DateTime.TryParse(l0.ApprovedAt, CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out em))
                throw Recusa("data da aprovação ilegível no registro da verba.");
            em = DateTime.SpecifyKind(em, DateTimeKind.Utc);
            var agora = _agoraUtc();
            if (em > agora.AddMinutes(2) || agora - em > _cfg.JanelaRegistro())
                throw Recusa("a aprovação não é desta operação; registre os dados junto com a aprovação.");
            // Precisão de segundos: é o que o conteúdo canônico guarda.
            return Tuple.Create(aprovador, new DateTime(em.Ticks - em.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc));
        }

        private static decimal Valor(decimal? v, string nome)
        {
            if (!v.HasValue || v.Value <= 0 || v.Value > SalarioMaximo) throw Recusa(nome + " ausente ou fora do intervalo permitido.");
            if (decimal.Round(v.Value, 2) != v.Value) throw Recusa(nome + " com mais de duas casas decimais.");
            return v.Value;
        }

        private static decimal Derivado(decimal anterior, decimal novo)
        {
            return Math.Round((novo / anterior - 1m) * 100m, 2, MidpointRounding.AwayFromZero);
        }

        private static bool Igual(string texto, Guid id)
        {
            Guid g;
            return Guid.TryParse(texto, out g) && g == id;
        }

        private static string Normalizar(string v)
        {
            if (v == null) return null;
            var t = string.Join(" ", v.Trim().Split(new[] { ' ', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)).Normalize(NormalizationForm.FormC);
            return t.Length == 0 ? null : t;
        }

        private static InvalidPluginExecutionException Recusa(string motivo)
        {
            return new InvalidPluginExecutionException("Cartas: aprovação não concluída porque " + motivo);
        }
    }

    /// <summary>Partes do JSON congelado da política lidas aqui (demais campos são ignorados).</summary>
    [DataContract]
    internal sealed class ConteudoPolitica
    {
        [DataMember(Name = "ledger")] public LancamentoPolitica[] Ledger { get; set; }
        [DataMember(Name = "reversals")] public LancamentoPolitica[] Reversals { get; set; }

        public static ConteudoPolitica Ler(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) throw new InvalidPluginExecutionException("Cartas: política de mérito sem conteúdo congelado.");
            try
            {
                var s = new DataContractJsonSerializer(typeof(ConteudoPolitica));
                using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                    return (ConteudoPolitica)s.ReadObject(ms);
            }
            catch (SerializationException)
            {
                throw new InvalidPluginExecutionException("Cartas: conteúdo da política de mérito ilegível.");
            }
        }
    }

    [DataContract]
    internal sealed class LancamentoPolitica
    {
        [DataMember(Name = "movementId")] public string MovementId { get; set; }
        [DataMember(Name = "requestId")] public string RequestId { get; set; }
        [DataMember(Name = "approvedBy")] public string ApprovedBy { get; set; }
        [DataMember(Name = "approvedAt")] public string ApprovedAt { get; set; }
    }
}
