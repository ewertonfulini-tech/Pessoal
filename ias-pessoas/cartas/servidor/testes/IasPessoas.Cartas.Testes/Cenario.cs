using System;
using Microsoft.Xrm.Sdk;

namespace IasPessoas.Cartas.Testes
{
    /// <summary>Esquema fictício da movimentação, apenas para os testes (o real virá da configuração).</summary>
    public sealed class Cenario
    {
        public const string Mov = "teste_movimentacao";
        public const int StatusRascunho = 1, StatusAprovado = 2, StatusCancelado = 3;
        public const int TipoMerito = 10, TipoPromocao = 20, TipoOutro = 30;

        public const string ConfigJson = @"{
  ""movimentacao"": {
    ""entidade"": ""teste_movimentacao"", ""status"": ""teste_status"", ""statusAprovado"": [2],
    ""tipo"": ""teste_tipo"", ""tiposMerito"": [10], ""tiposPromocao"": [20],
    ""colaborador"": ""teste_colaborador"", ""cenario"": ""teste_cenario"",
    ""vigencia"": ""teste_vigencia"", ""vigenciaSomenteData"": true,
    ""salarioAnterior"": ""teste_salarioanterior"", ""salarioNovo"": ""teste_salarionovo"",
    ""percentual"": ""teste_percentual"", ""cargoAnterior"": ""teste_cargoanterior"", ""cargoNovo"": ""teste_cargonovo"",
    ""aprovadoPor"": ""teste_aprovadopor"", ""solicitacao"": ""teste_solicitacao""
  },
  ""colaborador"": { ""entidade"": ""teste_colaborador"", ""nome"": ""teste_nome"" },
  ""cargo"": { ""entidade"": ""teste_cargo"", ""nome"": ""teste_nome"" },
  ""cenario"": { ""entidade"": ""teste_cenario"", ""nome"": ""teste_nome"" },
  ""modelos"": { ""merito"": ""merito-2027.1"", ""promocao"": ""promocao-2027.1"" },
  ""escalaPercentual"": ""pontos""
}";

        public readonly Base Base = new Base();
        public readonly ServicoFalso Usuario;
        public readonly ServicoFalso Sistema;
        public readonly Configuracao Config = Configuracao.Ler(ConfigJson);
        public readonly Guid Colaborador, CargoAnalista, CargoCoordenador, CenarioId, Aprovador;
        public DateTime Agora = new DateTime(2026, 12, 11, 17, 22, 0, DateTimeKind.Utc);

        public Cenario()
        {
            Usuario = new ServicoFalso(Base);
            Sistema = new ServicoFalso(Base);
            var def = new Entity("environmentvariabledefinition");
            def["schemaname"] = ProvedorConfiguracao.VariavelAmbiente;
            def["defaultvalue"] = ConfigJson;
            Base.Inserir(def);
            Colaborador = Inserir("teste_colaborador", "PESSOA FICTICIA 001");
            CargoAnalista = Inserir("teste_cargo", "Analista");
            CargoCoordenador = Inserir("teste_cargo", "Coordenadora de Programas Educacionais");
            CenarioId = Inserir("teste_cenario", "Cenário 2027");
            var u = new Entity("systemuser") { ["fullname"] = "Ewerton (aprovador fictício)" };
            Aprovador = Base.Inserir(u);
        }

        public Guid Inserir(string tabela, string nome)
        {
            var e = new Entity(tabela);
            e["teste_nome"] = nome;
            return Base.Inserir(e);
        }

        /// <summary>Movimentação de mérito válida: 20%, 10.000 → 12.000, vigência 01/02/2027.</summary>
        public Entity Movimentacao(int tipo = TipoMerito, int status = StatusRascunho)
        {
            var e = new Entity(Mov, Guid.NewGuid());
            e["teste_status"] = new OptionSetValue(status);
            e["statecode"] = new OptionSetValue(0);
            e["teste_tipo"] = new OptionSetValue(tipo);
            e["teste_colaborador"] = new EntityReference("teste_colaborador", Colaborador);
            e["teste_cenario"] = new EntityReference("teste_cenario", CenarioId);
            e["teste_vigencia"] = new DateTime(2027, 2, 1, 0, 0, 0, DateTimeKind.Utc);
            e["teste_salarioanterior"] = new Money(10000m);
            e["teste_salarionovo"] = new Money(12000m);
            e["teste_percentual"] = 20m;
            e["teste_aprovadopor"] = new EntityReference("systemuser", Aprovador);
            e["teste_solicitacao"] = "SOL-0001";
            if (tipo == TipoPromocao)
            {
                e["teste_cargoanterior"] = new EntityReference("teste_cargo", CargoAnalista);
                e["teste_cargonovo"] = new EntityReference("teste_cargo", CargoCoordenador);
            }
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

        public Provedor Aprovar(Entity mov) { return Atualizar(mov, m => m["teste_status"] = new OptionSetValue(StatusAprovado)); }
        public Provedor Cancelar(Entity mov) { return Atualizar(mov, m => m["teste_status"] = new OptionSetValue(StatusCancelado)); }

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
