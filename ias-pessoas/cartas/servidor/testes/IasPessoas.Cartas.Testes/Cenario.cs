using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xrm.Sdk;

namespace IasPessoas.Cartas.Testes
{
    /// <summary>
    /// Esquema real do IAS Pessoas (nomes conferidos no DEV), com dados fictícios em memória.
    /// Simula a aprovação nativa (situação "Aprovado" + lançamento no JSON congelado da política)
    /// seguida de iasp_RegistrarDadosCarta, como no lote OData da tela.
    /// </summary>
    public sealed class Cenario
    {
        public const string Mov = "iasp_movimentosalarial";
        public const string Politica = "iasp_politicaanualdemerito";
        public const string StatusRascunho = "Rascunho", StatusAprovado = "Aprovado", StatusCancelado = "Cancelado";
        public const string TipoMerito = "Mérito", TipoPromocao = "Promoção", TipoOutro = "Enquadramento";

        public const string ConfigJson = @"{
  ""movimentacao"": {
    ""entidade"": ""iasp_movimentosalarial"", ""status"": ""iasp_situacaodomovimento"",
    ""statusAprovado"": [""Aprovado"", ""Aplicado"", ""Efetivado""],
    ""tipo"": ""iasp_tipodemovimento"", ""tiposMerito"": [""Mérito""], ""tiposPromocao"": [""Promoção""],
    ""colaborador"": ""iasp_pessoa"", ""cenario"": ""iasp_cenarioorcamentario"",
    ""vigencia"": ""iasp_competencia"", ""vigenciaSomenteData"": true,
    ""percentual"": ""iasp_percentualindividual"", ""salarioNovo"": ""iasp_novosalario"",
    ""valorAbsoluto"": ""iasp_valorabsoluto"", ""cargoNovo"": ""iasp_novocargo""
  },
  ""colaborador"": { ""entidade"": ""iasp_pessoa"", ""nome"": ""iasp_nomedapessoaouvaga"", ""salarioReferencia"": ""iasp_salariodereferencia"" },
  ""cenario"": { ""entidade"": ""iasp_cenarioorcamentario"", ""nome"": ""iasp_nomedocenario"" },
  ""politica"": { ""entidade"": ""iasp_politicaanualdemerito"", ""conteudo"": ""iasp_conteudocongelado"" },
  ""modelos"": { ""merito"": ""merito-2027.1"", ""promocao"": ""promocao-2027.1"" },
  ""escalaPercentual"": ""pontos"",
  ""fusoNegocio"": ""America/Sao_Paulo""
}";

        public readonly Base Base = new Base();
        public readonly ServicoFalso Usuario;
        public readonly ServicoFalso Sistema;
        public readonly Configuracao Config = Configuracao.Ler(ConfigJson);
        public readonly Guid Colaborador, CenarioId, Aprovador, PoliticaId, OrganizacaoId;
        public static readonly Guid UsuarioSistema = Guid.Parse("00000000-0000-4000-8000-00000000c0de");
        public DateTime Agora = new DateTime(2026, 12, 11, 17, 22, 0, DateTimeKind.Utc);
        public readonly Dictionary<Guid, Guid> Solicitacoes = new Dictionary<Guid, Guid>();
        private readonly List<string> _ledger = new List<string>();
        private readonly List<string> _reversals = new List<string>();

        public Cenario()
        {
            Usuario = new ServicoFalso(Base);
            Sistema = new ServicoFalso(Base);
            var def = new Entity("environmentvariabledefinition");
            def["schemaname"] = ProvedorConfiguracao.VariavelAmbiente;
            def["defaultvalue"] = ConfigJson;
            Base.Inserir(def);
            OrganizacaoId = Base.Inserir(new Entity("organization") { ["systemuserid"] = UsuarioSistema });
            var p = new Entity("iasp_pessoa");
            p["iasp_nomedapessoaouvaga"] = "PESSOA FICTICIA 001";
            p["iasp_salariodereferencia"] = new Money(9500m);
            Colaborador = Base.Inserir(p);
            var cen = new Entity("iasp_cenarioorcamentario");
            cen["iasp_nomedocenario"] = "Cenário 2027";
            CenarioId = Base.Inserir(cen);
            Aprovador = Base.Inserir(new Entity("systemuser") { ["fullname"] = "Ewerton (aprovador fictício)" });
            var pol = new Entity(Politica);
            pol["statecode"] = new OptionSetValue(0);
            PoliticaId = Base.Inserir(pol);
            GravarPolitica();
        }

        /// <summary>Movimentação de mérito válida: 20%, vigência 01/02/2027 (gravada 00:00 UTC).</summary>
        public Entity Movimentacao(string tipo = TipoMerito, string status = StatusRascunho)
        {
            var e = new Entity(Mov, Guid.NewGuid());
            e["iasp_situacaodomovimento"] = status;
            e["statecode"] = new OptionSetValue(0);
            e["iasp_tipodemovimento"] = tipo;
            e["iasp_pessoa"] = new EntityReference("iasp_pessoa", Colaborador);
            e["iasp_cenarioorcamentario"] = new EntityReference("iasp_cenarioorcamentario", CenarioId);
            e["iasp_competencia"] = new DateTime(2027, 2, 1, 0, 0, 0, DateTimeKind.Utc);
            e["iasp_percentualindividual"] = 20m;
            if (tipo == TipoPromocao) e["iasp_novocargo"] = "Coordenadora de Programas Educacionais";
            Base.Inserir(e);
            return Base.Tabela(Mov)[e.Id];
        }

        /// <summary>Simula o Update da movimentação passando pelo plug-in (imagens pré e pós).</summary>
        public Provedor Atualizar(Entity mov, Action<Entity> mudar)
        {
            var pre = Base.Copiar(mov);
            mudar(mov);
            var pos = Base.Copiar(mov);
            var c = new ContextoFalso
            {
                MessageName = "Update", PrimaryEntityName = Mov, PrimaryEntityId = mov.Id,
                InitiatingUserId = Aprovador, OperationCreatedOn = Agora,
            };
            c.PreEntityImages["pre"] = pre;
            c.PostEntityImages["post"] = pos;
            var p = new Provedor(c, Usuario, Sistema);
            new PluginMovimentacao().Execute(p);
            return p;
        }

        /// <summary>Aprovação nativa: situação + lançamento no ledger (o que iasp_AprovarMovimentoMerito faz).</summary>
        public Guid AprovarNativo(Entity mov, Guid? aprovador = null, DateTime? em = null)
        {
            var solicitacao = Guid.NewGuid();
            Solicitacoes[mov.Id] = solicitacao;
            mov["iasp_situacaodomovimento"] = StatusAprovado;
            _ledger.Add("{\"movementId\":\"" + mov.Id + "\",\"requestId\":\"" + solicitacao + "\",\"sourceHash\":\"" + new string('a', 64) +
                        "\",\"amount\":8779.85,\"approvedBy\":\"" + (aprovador ?? Aprovador) + "\",\"approvedAt\":\"" +
                        (em ?? Agora.AddSeconds(-1).AddTicks(6086784)).ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'") +
                        "\",\"costAttested\":true,\"reviewedMovementVersion\":\"2871131\"}");
            GravarPolitica();
            return solicitacao;
        }

        public EntradaRegistro Entrada(Entity mov, decimal anterior = 10000m, decimal novo = 12000m, string cargoAnterior = "Analista")
        {
            return new EntradaRegistro
            {
                PoliticaId = PoliticaId,
                MovimentacaoId = mov.Id,
                SolicitacaoId = Solicitacoes[mov.Id],
                SalarioAnterior = anterior,
                SalarioNovo = novo,
                CargoAnterior = cargoAnterior,
            };
        }

        /// <summary>Executa iasp_RegistrarDadosCarta pela Custom API (mesma transação, no Dataverse).</summary>
        public ContextoFalso Registrar(EntradaRegistro e, Guid? chamador = null)
        {
            var ctx = new ContextoFalso { MessageName = "iasp_RegistrarDadosCarta", Stage = 30, InitiatingUserId = chamador ?? Aprovador };
            ctx.InputParameters["PoliticaId"] = e.PoliticaId;
            ctx.InputParameters["MovimentacaoId"] = e.MovimentacaoId;
            ctx.InputParameters["SolicitacaoId"] = e.SolicitacaoId;
            ctx.InputParameters["SalarioAnterior"] = e.SalarioAnterior;
            ctx.InputParameters["SalarioNovo"] = e.SalarioNovo;
            if (e.CargoAnterior != null) ctx.InputParameters["CargoAnterior"] = e.CargoAnterior;
            new PluginRegistrarDadosCarta { Relogio = () => Agora }.Execute(new Provedor(ctx, Usuario, Sistema));
            return ctx;
        }

        /// <summary>Lote completo da tela: aprovação nativa + registro dos dados da carta.</summary>
        public ContextoFalso Aprovar(Entity mov, decimal anterior = 10000m, decimal novo = 12000m, string cargoAnterior = "Analista")
        {
            AprovarNativo(mov);
            return Registrar(Entrada(mov, anterior, novo, cargoAnterior));
        }

        public Provedor Cancelar(Entity mov)
        {
            _reversals.Add("{\"movementId\":\"" + mov.Id + "\",\"requestId\":\"" + Guid.NewGuid() + "\"}");
            GravarPolitica();
            return Atualizar(mov, m => m["iasp_situacaodomovimento"] = StatusCancelado);
        }

        private void GravarPolitica()
        {
            Base.Tabela(Politica)[PoliticaId]["iasp_conteudocongelado"] =
                "{\"format\":\"ias-pessoas-merit-policy\",\"version\":2,\"state\":\"approved\",\"pool\":98183.28,\"used\":8779.85," +
                "\"references\":[{\"personId\":\"" + Colaborador + "\"}],\"ledger\":[" + string.Join(",", _ledger) +
                "],\"reversals\":[" + string.Join(",", _reversals) + "]}";
        }

        public ServicoCarta Servico() { return new ServicoCarta(Config, Usuario, Sistema, () => Agora); }

        public Entity Instantaneo(Guid movId)
        {
            return CapturaInstantaneo.BuscarPorMovimentacao(Sistema, movId, new Microsoft.Xrm.Sdk.Query.ColumnSet(true));
        }

        public static Signatarios Assinaturas(string data = "2027-01-15")
        {
            return new Signatarios
            {
                LiderancaNome = "Liderança Fictícia",
                LiderancaCargo = "Diretora Fictícia",
                GenteCulturaNome = "Responsável G&C Fictício",
                DataEmissaoIso = data,
            };
        }
    }
}
