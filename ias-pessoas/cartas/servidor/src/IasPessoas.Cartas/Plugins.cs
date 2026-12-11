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
    /// Etapas: Create e Update da movimentação, pós-operação, SÍNCRONO (mesma transação).
    /// Update: filtrar por status e statecode; imagem prévia "pre" e imagem posterior "post" com
    /// todas as colunas mapeadas. Create: imagem posterior "post".
    /// Ao entrar em "aprovada": cria o instantâneo (falha desfaz a aprovação).
    /// Ao sair de "aprovada": marca as emissões existentes como de movimento cancelado.
    /// </summary>
    public sealed class PluginMovimentacao : PluginBase
    {
        protected override void Executar(IPluginExecutionContext contexto, IOrganizationService usuario,
                                         IOrganizationService sistema, ITracingService rastro)
        {
            if (contexto.Stage != 40 || contexto.Mode != 0)
                throw new InvalidPluginExecutionException("Cartas: etapa da movimentação deve ser pós-operação síncrona.");
            if (contexto.Depth > 8) return;

            var cfg = ProvedorConfiguracao.Ler(sistema);
            if (contexto.PrimaryEntityName != cfg.Movimentacao.Entidade)
                throw new InvalidPluginExecutionException("Cartas: etapa registrada em tabela diferente da configurada.");

            Entity pre = null, pos = null;
            if (contexto.PreEntityImages.Contains("pre")) pre = contexto.PreEntityImages["pre"];
            if (contexto.PostEntityImages.Contains("post")) pos = contexto.PostEntityImages["post"];
            if (pos == null) throw new InvalidPluginExecutionException("Cartas: imagem posterior 'post' não registrada.");
            if (contexto.MessageName == "Update" && pre == null)
                throw new InvalidPluginExecutionException("Cartas: imagem prévia 'pre' não registrada.");

            var captura = new CapturaInstantaneo(cfg, sistema);
            var antes = captura.Aprovada(pre);
            var depois = captura.Aprovada(pos);

            if (!antes && depois) CriarInstantaneo(contexto, cfg, captura, pos, sistema, rastro);
            else if (antes && !depois) MarcarEmissoesCanceladas(contexto, pos.Id, sistema, rastro);
        }

        private static void CriarInstantaneo(IPluginExecutionContext contexto, Configuracao cfg, CapturaInstantaneo captura,
                                             Entity pos, IOrganizationService sistema, ITracingService rastro)
        {
            if (captura.Tipo(pos) == null)
            {
                rastro.Trace("Movimentação {0}: tipo sem carta; instantâneo não criado.", pos.Id);
                return;
            }
            var dados = captura.Montar(pos, contexto.InitiatingUserId, contexto.OperationCreatedOn);
            var existente = CapturaInstantaneo.BuscarPorMovimentacao(sistema, pos.Id, new ColumnSet(Esquema.Instantaneo.Hash));
            if (existente != null)
            {
                if (existente.GetAttributeValue<string>(Esquema.Instantaneo.Hash) == dados.Hash()) return; // reaprovação idêntica
                throw new InvalidPluginExecutionException(
                    "Esta movimentação já foi aprovada antes com outros valores e possui carta registrada. " +
                    "Para alterar valores aprovados, crie uma nova movimentação.");
            }
            contexto.SharedVariables[Esquema.MarcadorOrigem] = "aprovacao";
            sistema.Create(CapturaInstantaneo.ParaEntidade(dados, cfg.Movimentacao.Entidade));
            rastro.Trace("Movimentação {0}: instantâneo criado ({1}).", pos.Id, dados.Situacao());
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
                if (!TemMarcador(contexto))
                    throw new InvalidPluginExecutionException("Registros de cartas só podem ser criados pela aprovação ou pela emissão.");
                return;
            }

            if (msg == "Update")
            {
                var alvo = contexto.InputParameters["Target"] as Entity;
                var alteradas = alvo == null ? new List<string>() :
                    alvo.Attributes.Keys.Where(k => !ColunasSistema.Contains(k) && k != Id(entidade)).ToList();
                if (alteradas.Count == 0) return;
                if (entidade == Esquema.Emissao.Entidade && TemMarcador(contexto) &&
                    alteradas.All(k => k == Esquema.Emissao.Situacao))
                    return;
                throw new InvalidPluginExecutionException("Registros de cartas não podem ser alterados (" + string.Join(", ", alteradas) + ").");
            }
        }

        private static string Id(string entidade)
        {
            return entidade == Esquema.Instantaneo.Entidade ? Esquema.Instantaneo.Id : Esquema.Emissao.Id;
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
            var r = new ServicoCarta(cfg, usuario, sistema, () => DateTime.UtcNow).Emitir(id, p["ChaveIdempotencia"] as string, s);
            rastro.Trace("EmitirCarta {0}: {1} {2}", id, r.Codigo, r.EmissaoId);
            contexto.OutputParameters["Resultado"] = r.ParaJson();
        }
    }
}
