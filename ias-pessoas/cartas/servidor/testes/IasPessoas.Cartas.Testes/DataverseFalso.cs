using System;
using System.Collections.Generic;
using System.Linq;
using System.ServiceModel;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;

namespace IasPessoas.Cartas.Testes
{
    /// <summary>Armazenamento em memória compartilhado entre o serviço do usuário e o do sistema.</summary>
    public sealed class Base
    {
        public readonly Dictionary<string, Dictionary<Guid, Entity>> Tabelas = new Dictionary<string, Dictionary<Guid, Entity>>();
        /// <summary>Chaves alternativas: tabela → coluna única.</summary>
        public readonly Dictionary<string, string> ChavesUnicas = new Dictionary<string, string>
        {
            { Esquema.Instantaneo.Entidade, Esquema.Instantaneo.Movimentacao },
            { Esquema.Emissao.Entidade, Esquema.Emissao.ChaveIdempotencia },
        };
        /// <summary>Gatilho executado antes de cada Create (simula outra transação concorrente).</summary>
        public Action<Entity> AntesDeCriar;

        public Dictionary<Guid, Entity> Tabela(string nome)
        {
            Dictionary<Guid, Entity> t;
            if (!Tabelas.TryGetValue(nome, out t)) Tabelas[nome] = t = new Dictionary<Guid, Entity>();
            return t;
        }

        public Guid Inserir(Entity e)
        {
            var id = e.Id == Guid.Empty ? Guid.NewGuid() : e.Id;
            var copia = Copiar(e);
            copia.Id = id;
            copia[e.LogicalName + "id"] = id;
            Tabela(e.LogicalName)[id] = copia;
            return id;
        }

        public static Entity Copiar(Entity e)
        {
            var c = new Entity(e.LogicalName, e.Id);
            foreach (var kv in e.Attributes) c[kv.Key] = kv.Value;
            return c;
        }
    }

    public sealed class ServicoFalso : IOrganizationService
    {
        public const int PrivilegeDenied = unchecked((int)0x80040220);
        public const int DuplicateRecord = unchecked((int)0x80040237);

        private readonly Base _base;
        /// <summary>Colunas protegidas por segurança de coluna: voltam ausentes/nulas.</summary>
        public readonly HashSet<string> ColunasOcultas = new HashSet<string>();
        /// <summary>Tabelas sem privilégio de leitura.</summary>
        public readonly HashSet<string> SemLeitura = new HashSet<string>();
        public readonly HashSet<string> SemCriacao = new HashSet<string>();
        public int Criacoes;

        public ServicoFalso(Base b) { _base = b; }

        private static FaultException<OrganizationServiceFault> Falha(int codigo, string msg)
        {
            return new FaultException<OrganizationServiceFault>(new OrganizationServiceFault { ErrorCode = codigo, Message = msg }, new FaultReason(msg));
        }

        public Guid Create(Entity entity)
        {
            if (SemCriacao.Contains(entity.LogicalName)) throw Falha(PrivilegeDenied, "Sem privilégio de criação");
            _base.AntesDeCriar?.Invoke(entity);
            string chave;
            if (_base.ChavesUnicas.TryGetValue(entity.LogicalName, out chave))
            {
                var valor = Normal(entity.Contains(chave) ? entity[chave] : null);
                if (_base.Tabela(entity.LogicalName).Values.Any(e => Equals(Normal(e.Contains(chave) ? e[chave] : null), valor)))
                    throw Falha(DuplicateRecord, "Chave duplicada");
            }
            Criacoes++;
            return _base.Inserir(entity);
        }

        public Entity Retrieve(string entityName, Guid id, ColumnSet columnSet)
        {
            if (SemLeitura.Contains(entityName)) throw Falha(PrivilegeDenied, "Sem privilégio de leitura");
            Entity e;
            if (!_base.Tabela(entityName).TryGetValue(id, out e)) throw Falha(unchecked((int)0x80040217), "Não encontrado");
            return Projetar(e, columnSet);
        }

        public EntityCollection RetrieveMultiple(QueryBase query)
        {
            var q = (QueryExpression)query;
            if (SemLeitura.Contains(q.EntityName)) throw Falha(PrivilegeDenied, "Sem privilégio de leitura");
            IEnumerable<Entity> linhas = _base.Tabela(q.EntityName).Values;
            linhas = linhas.Where(e => Atende(e, q.Criteria));
            foreach (var l in q.LinkEntities)
            {
                if (l.JoinOperator == JoinOperator.LeftOuter) continue;
                var link = l;
                linhas = linhas.Where(e =>
                {
                    var valor = Normal(e.Contains(link.LinkFromAttributeName) ? e[link.LinkFromAttributeName] : null);
                    return _base.Tabela(link.LinkToEntityName).Values.Any(o =>
                        Equals(Normal(o.Contains(link.LinkToAttributeName) ? o[link.LinkToAttributeName] : null), valor) &&
                        Atende(o, link.LinkCriteria));
                });
            }
            var lista = linhas.Select(e => Projetar(e, q.ColumnSet)).ToList();
            if (q.TopCount.HasValue) lista = lista.Take(q.TopCount.Value).ToList();
            return new EntityCollection(lista);
        }

        public void Update(Entity entity)
        {
            var atual = _base.Tabela(entity.LogicalName)[entity.Id];
            foreach (var kv in entity.Attributes) atual[kv.Key] = kv.Value;
        }

        public void Delete(string entityName, Guid id) { _base.Tabela(entityName).Remove(id); }
        public OrganizationResponse Execute(OrganizationRequest request) { throw new NotSupportedException(); }
        public void Associate(string a, Guid b, Relationship c, EntityReferenceCollection d) { throw new NotSupportedException(); }
        public void Disassociate(string a, Guid b, Relationship c, EntityReferenceCollection d) { throw new NotSupportedException(); }

        private Entity Projetar(Entity e, ColumnSet cs)
        {
            var r = new Entity(e.LogicalName, e.Id);
            foreach (var kv in e.Attributes)
            {
                if (!cs.AllColumns && !cs.Columns.Contains(kv.Key)) continue;
                if (ColunasOcultas.Contains(kv.Key)) continue;
                r[kv.Key] = kv.Value;
            }
            return r;
        }

        private static bool Atende(Entity e, FilterExpression f)
        {
            foreach (var c in f.Conditions)
            {
                if (c.Operator != ConditionOperator.Equal) throw new NotSupportedException(c.Operator.ToString());
                var v = Normal(e.Contains(c.AttributeName) ? e[c.AttributeName] : null);
                if (!Equals(v, Normal(c.Values[0]))) return false;
            }
            return true;
        }

        private static object Normal(object v)
        {
            if (v is EntityReference) return ((EntityReference)v).Id;
            if (v is OptionSetValue) return ((OptionSetValue)v).Value;
            if (v is string && Guid.TryParse((string)v, out var g)) return g;
            return v;
        }
    }

    public sealed class ContextoFalso : IPluginExecutionContext
    {
        public int Stage { get; set; } = 40;
        public IPluginExecutionContext ParentContext { get; set; }
        public int Mode { get; set; }
        public int IsolationMode { get; set; } = 2;
        public int Depth { get; set; } = 1;
        public string MessageName { get; set; }
        public string PrimaryEntityName { get; set; }
        public Guid? RequestId { get; set; }
        public string SecondaryEntityName { get; set; }
        public ParameterCollection InputParameters { get; set; } = new ParameterCollection();
        public ParameterCollection OutputParameters { get; set; } = new ParameterCollection();
        public ParameterCollection SharedVariables { get; set; } = new ParameterCollection();
        public Guid UserId { get; set; } = Guid.NewGuid();
        public Guid InitiatingUserId { get; set; }
        public Guid BusinessUnitId { get; set; }
        public Guid OrganizationId { get; set; }
        public string OrganizationName { get; set; }
        public Guid PrimaryEntityId { get; set; }
        public EntityImageCollection PreEntityImages { get; set; } = new EntityImageCollection();
        public EntityImageCollection PostEntityImages { get; set; } = new EntityImageCollection();
        public EntityReference OwningExtension { get; set; }
        public Guid CorrelationId { get; set; }
        public bool IsExecutingOffline { get; set; }
        public bool IsOfflinePlayback { get; set; }
        public bool IsInTransaction { get; set; } = true;
        public Guid OperationId { get; set; }
        public DateTime OperationCreatedOn { get; set; }
    }

    public sealed class Rastro : ITracingService
    {
        public readonly List<string> Linhas = new List<string>();
        public void Trace(string format, params object[] args) { Linhas.Add(string.Format(format, args)); }
    }

    public sealed class Provedor : IServiceProvider, IOrganizationServiceFactory
    {
        public readonly ContextoFalso Contexto;
        public readonly ServicoFalso Usuario;
        public readonly ServicoFalso Sistema;
        public readonly Rastro Rastro = new Rastro();

        public Provedor(ContextoFalso c, ServicoFalso usuario, ServicoFalso sistema) { Contexto = c; Usuario = usuario; Sistema = sistema; }

        public object GetService(Type t)
        {
            if (t == typeof(IPluginExecutionContext)) return Contexto;
            if (t == typeof(IOrganizationServiceFactory)) return this;
            if (t == typeof(ITracingService)) return Rastro;
            return null;
        }

        public IOrganizationService CreateOrganizationService(Guid? userId) { return userId.HasValue ? Usuario : Sistema; }
    }
}
