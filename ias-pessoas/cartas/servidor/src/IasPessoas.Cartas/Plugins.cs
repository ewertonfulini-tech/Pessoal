using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;

namespace IasPessoas.Cartas
{
    /// <summary>
    /// Lê a configuração da variável de ambiente iasp_CartasConfiguracao (transportável na
    /// solução; o valor é definido por ambiente). Custom APIs não têm configuração de etapa,
    /// por isso todas as classes usam a mesma fonte.
    /// </summary>
    public static class ProvedorConfiguracao
    {
        public const string VariavelAmbiente = "iasp_CartasConfiguracao";

        public static Configuracao Ler(IOrganizationService sistema)
        {
            var q = new QueryExpression("environmentvariabledefinition")
            {
                ColumnSet = new ColumnSet("defaultvalue"),
                TopCount = 1,
            };
            q.Criteria.AddCondition("schemaname", ConditionOperator.Equal, VariavelAmbiente);
            var valor = q.AddLink("environmentvariablevalue", "environmentvariabledefinitionid", "environmentvariabledefinitionid", JoinOperator.LeftOuter);
            valor.EntityAlias = "v";
            valor.Columns = new ColumnSet("value");
            var r = sistema.RetrieveMultiple(q).Entities;
            if (r.Count == 0) throw new ErroConfiguracao("Variável de ambiente " + VariavelAmbiente + " não encontrada.");
            var atual = r[0].GetAttributeValue<AliasedValue>("v.value");
            var json = atual != null ? atual.Value as string : r[0].GetAttributeValue<string>("defaultvalue");
            return Configuracao.Ler(json);
        }
    }

    public abstract class PluginBase : IPlugin
    {
        public void Execute(IServiceProvider provedor)
        {
            var contexto = (IPluginExecutionContext)provedor.GetService(typeof(IPluginExecutionContext));
            var fabrica = (IOrganizationServiceFactory)provedor.GetService(typeof(IOrganizationServiceFactory));
            var rastro = (ITracingService)provedor.GetService(typeof(ITracingService));
            try
            {
                Executar(contexto, fabrica.CreateOrganizationService(contexto.UserId), fabrica.CreateOrganizationService(null), rastro);
            }
            catch (ErroConfiguracao e)
            {
                rastro.Trace("Configuração: {0}", e.Message);
                throw new InvalidPluginExecutionException("Cartas: " + e.Message);
            }
        }

        protected abstract void Executar(IPluginExecutionContext contexto, IOrganizationService usuario,
                                         IOrganizationService sistema, ITracingService rastro);

        protected static bool TemMarcador(IPluginExecutionContext contexto)
        {
            for (var c = contexto; c != null; c = c.ParentContext)
                if (c.SharedVariables != null && c.SharedVariables.ContainsKey(Esquema.MarcadorOrigem)) return true;
            return false;
        }
    }

    /// <summary>
    /// Etapa: Update da movimentação, pós-operação, SÍNCRONO (mesma transação), com filtro na
    /// coluna de situação e statecode; imagens "pre" e "post" com essas colunas.
    /// Ao sair de "aprovada" (cancelamento da aprovação): marca as emissões existentes como de
    /// movimento cancelado posteriormente. A criação do instantâneo é feita por
    /// iasp_RegistrarDadosCarta, no mesmo lote da aprovação.
    /// </summary>
    public sealed class PluginMovimentacao : PluginBase
    {
        protected override void Executar(IPluginExecutionContext contexto, IOrganizationService usuario,
                                         IOrganizationService sistema, ITracingService rastro)
        {
            if (contexto.Stage != 40 || contexto.Mode != 0 || contexto.MessageName != "Update")
                throw new InvalidPluginExecutionException("Cartas: etapa da movimentação deve ser Update pós-operação síncrona.");

            var cfg = ProvedorConfiguracao.Ler(sistema);
            if (contexto.PrimaryEntityName != cfg.Movimentacao.Entidade)
                throw new InvalidPluginExecutionException("Cartas: etapa registrada em tabela diferente da configurada.");

            if (!contexto.PreEntityImages.Contains("pre") || !contexto.PostEntityImages.Contains("post"))
                throw new InvalidPluginExecutionException("Cartas: imagens 'pre' e 'post' não registradas.");

            var captura = new CapturaInstantaneo(cfg);
            var pos = contexto.PostEntityImages["post"];
            if (captura.Aprovada(contexto.PreEntityImages["pre"]) && !captura.Aprovada(pos))
                MarcarEmissoesCanceladas(contexto, pos.Id, sistema, rastro);
        }

        private static void MarcarEmissoesCanceladas(IPluginExecutionContext contexto, Guid movimentacaoId,
                                                     IOrganizationService sistema, ITracingService rastro)
        {
            var q = new QueryExpression(Esquema.Emissao.Entidade) { ColumnSet = new ColumnSet(Esquema.Emissao.Situacao) };
            q.Criteria.AddCondition(Esquema.Emissao.Situacao, ConditionOperator.Equal, SituacaoEmissao.Emitida);
            var l = q.AddLink(Esquema.Instantaneo.Entidade, Esquema.Emissao.Instantaneo, Esquema.Instantaneo.Id);
            l.LinkCriteria.AddCondition(Esquema.Instantaneo.Movimentacao, ConditionOperator.Equal, movimentacaoId);
            var emissoes = sistema.RetrieveMultiple(q).Entities;
            if (emissoes.Count == 0) return;
            contexto.SharedVariables[Esquema.MarcadorOrigem] = "cancelamento";
            foreach (var e in emissoes)
            {
                var u = new Entity(Esquema.Emissao.Entidade, e.Id);
                u[Esquema.Emissao.Situacao] = SituacaoEmissao.MovimentoCanceladoPosteriormente;
                sistema.Update(u);
            }
            rastro.Trace("Movimentação {0}: {1} emissão(ões) marcadas como canceladas posteriormente.", movimentacaoId, emissoes.Count);
        }
    }

    /// <summary>
    /// Etapas de pré-validação, síncronas:
    /// iasp_cartainstantaneo: Create, Update, Delete. iasp_cartaemissao: Create, Update, Delete.
    /// Defesa em profundidade; os papéis de segurança também devem negar escrita ao RH.
    /// </summary>
    public sealed class PluginProtecao : PluginBase
    {
        private static readonly HashSet<string> ColunasSistema = new HashSet<string>
        {
            "modifiedon", "modifiedby", "modifiedonbehalfby", "versionnumber"
        };

        protected override void Executar(IPluginExecutionContext contexto, IOrganizationService usuario,
                                         IOrganizationService sistema, ITracingService rastro)
        {
            var entidade = contexto.PrimaryEntityName;
            var msg = contexto.MessageName;
            if (entidade != Esquema.Instantaneo.Entidade && entidade != Esquema.Emissao.Entidade) return;

            if (msg == "Delete")
                throw new InvalidPluginExecutionException("Registros de cartas não podem ser excluídos.");

            if (msg == "Create")
            {
                if (!PeloSistema(contexto, sistema) && !TemMarcador(contexto))
                    throw new InvalidPluginExecutionException("Registros de cartas só podem ser criados pela aprovação ou pela emissão.");
                return;
            }

            if (msg == "Update")
            {
                var alvo = contexto.InputParameters["Target"] as Entity;
                var alteradas = alvo == null ? new List<string>() :
                    alvo.Attributes.Keys.Where(k => !ColunasSistema.Contains(k) && k != Id(entidade)).ToList();
                if (alteradas.Count == 0) return;
                if (entidade == Esquema.Emissao.Entidade && (PeloSistema(contexto, sistema) || TemMarcador(contexto)) &&
                    alteradas.All(k => k == Esquema.Emissao.Situacao))
                    return;
                throw new InvalidPluginExecutionException("Registros de cartas não podem ser alterados (" + string.Join(", ", alteradas) + ").");
            }
        }

        private static string Id(string entidade)
        {
            return entidade == Esquema.Instantaneo.Entidade ? Esquema.Instantaneo.Id : Esquema.Emissao.Id;
        }

        /// <summary>
        /// Gravação feita pelo serviço do SISTEMA dentro de um plug-in das cartas: o usuário da
        /// operação (SYSTEM) difere de quem a iniciou. Uma chamada direta, mesmo de quem tem
        /// privilégio na tabela, tem os dois iguais. (No DEV, nem as variáveis compartilhadas nem
        /// a cadeia ParentContext da Custom API chegam à criação filha.)
        /// </summary>
        /// <summary>
        /// Gravação feita pelo serviço do SISTEMA (CreateOrganizationService(null)) dentro de um
        /// plug-in das cartas: a operação roda como o usuário SYSTEM da organização
        /// (organization.systemuserid), que nenhum usuário pode representar numa chamada direta.
        /// Conferido no DEV: na criação filha, UserId = InitiatingUserId = SYSTEM; numa chamada
        /// direta, ambos são o próprio usuário. Variáveis compartilhadas e ParentContext da
        /// Custom API não chegam à criação filha.
        /// </summary>
        private static bool PeloSistema(IPluginExecutionContext contexto, IOrganizationService sistema)
        {
            if (contexto.UserId == Guid.Empty || contexto.OrganizationId == Guid.Empty) return false;
            var org = sistema.Retrieve("organization", contexto.OrganizationId, new ColumnSet("systemuserid"));
            var id = org.GetAttributeValue<Guid?>("systemuserid") ?? (org.GetAttributeValue<EntityReference>("systemuserid")?.Id);
            return id.HasValue && id.Value != Guid.Empty && id.Value == contexto.UserId;
        }
    }

    /// <summary>
    /// Custom API iasp_RegistrarDadosCarta (ação, não vinculada). Enviada no MESMO conjunto de
    /// alterações ($batch changeset) que iasp_AprovarMovimentoMerito.
    /// Entradas: PoliticaId, MovimentacaoId, SolicitacaoId (Guid); SalarioAnterior, SalarioNovo
    /// (Decimal); CargoAnterior (String, opcional). Saída: Resultado (String, JSON).
    /// </summary>
    public sealed class PluginRegistrarDadosCarta : PluginBase
    {
        /// <summary>Relógio substituível somente nos testes.</summary>
        internal Func<DateTime> Relogio = () => DateTime.UtcNow;

        protected override void Executar(IPluginExecutionContext contexto, IOrganizationService usuario,
                                         IOrganizationService sistema, ITracingService rastro)
        {
            var cfg = ProvedorConfiguracao.Ler(sistema);
            var p = contexto.InputParameters;
            var e = new EntradaRegistro
            {
                PoliticaId = Ler<Guid>(p, "PoliticaId"),
                MovimentacaoId = Ler<Guid>(p, "MovimentacaoId"),
                SolicitacaoId = Ler<Guid>(p, "SolicitacaoId"),
                SalarioAnterior = p.Contains("SalarioAnterior") ? p["SalarioAnterior"] as decimal? : null,
                SalarioNovo = p.Contains("SalarioNovo") ? p["SalarioNovo"] as decimal? : null,
                CargoAnterior = p.Contains("CargoAnterior") ? p["CargoAnterior"] as string : null,
            };
            var r = new RegistroDadosCarta(cfg, sistema, Relogio)
                .Registrar(e, contexto.InitiatingUserId, () => contexto.SharedVariables[Esquema.MarcadorOrigem] = "aprovacao");
            rastro.Trace("RegistrarDadosCarta {0}: {1} {2}", e.MovimentacaoId, r.Codigo, r.Situacao);
            contexto.OutputParameters["Resultado"] = r.ParaJson();
        }

        private static T Ler<T>(ParameterCollection p, string nome) where T : struct
        {
            return p.Contains(nome) && p[nome] is T ? (T)p[nome] : default(T);
        }
    }

    /// <summary>
    /// Custom API iasp_ObterDadosCarta (ação, não vinculada; somente leitura).
    /// Entrada: MovimentacaoId (Guid). Saída: Resultado (String, JSON).
    /// </summary>
    public sealed class PluginObterDadosCarta : PluginBase
    {
        protected override void Executar(IPluginExecutionContext contexto, IOrganizationService usuario,
                                         IOrganizationService sistema, ITracingService rastro)
        {
            var cfg = ProvedorConfiguracao.Ler(sistema);
            var id = (Guid)contexto.InputParameters["MovimentacaoId"];
            var r = new ServicoCarta(cfg, usuario, sistema, () => DateTime.UtcNow).ObterDados(id);
            rastro.Trace("ObterDadosCarta {0}: {1}", id, r.Codigo);
            contexto.OutputParameters["Resultado"] = r.ParaJson();
        }
    }

    /// <summary>
    /// Custom API iasp_EmitirCarta (ação, não vinculada).
    /// Entradas: MovimentacaoId (Guid), ChaveIdempotencia, LiderancaNome, LiderancaCargo,
    /// GenteCulturaNome, DataEmissao (String AAAA-MM-DD). Saída: Resultado (String, JSON).
    /// </summary>
    public sealed class PluginEmitirCarta : PluginBase
    {
        protected override void Executar(IPluginExecutionContext contexto, IOrganizationService usuario,
                                         IOrganizationService sistema, ITracingService rastro)
        {
            var cfg = ProvedorConfiguracao.Ler(sistema);
            var p = contexto.InputParameters;
            var id = (Guid)p["MovimentacaoId"];
            var s = new Signatarios
            {
                LiderancaNome = p["LiderancaNome"] as string,
                LiderancaCargo = p["LiderancaCargo"] as string,
                GenteCulturaNome = p["GenteCulturaNome"] as string,
                DataEmissaoIso = p["DataEmissao"] as string,
            };
            contexto.SharedVariables[Esquema.MarcadorOrigem] = "emissao";
            var r = new ServicoCarta(cfg, usuario, sistema, () => DateTime.UtcNow, contexto.InitiatingUserId).Emitir(id, p["ChaveIdempotencia"] as string, s);
            rastro.Trace("EmitirCarta {0}: {1} {2}", id, r.Codigo, r.EmissaoId);
            contexto.OutputParameters["Resultado"] = r.ParaJson();
        }
    }
}
