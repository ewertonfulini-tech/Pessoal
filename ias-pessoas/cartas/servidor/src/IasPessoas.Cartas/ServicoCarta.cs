using System;
using System.Collections.Generic;
using System.ServiceModel;
using System.Text;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;

namespace IasPessoas.Cartas
{
    public static class CodigoResultado
    {
        public const string Ok = "Ok";
        public const string MovimentoNaoAprovadoOuInativo = "MovimentoNaoAprovadoOuInativo";
        public const string SemInstantaneo = "SemInstantaneo";
        public const string Pendente = "Pendente";
        public const string SemAcesso = "SemAcesso";
        public const string IntegridadeViolada = "IntegridadeViolada";
        public const string DadosInvalidos = "DadosInvalidos";
        public const string ChaveReutilizada = "ChaveReutilizada";
    }

    public sealed class Signatarios
    {
        public string LiderancaNome { get; set; }
        public string LiderancaCargo { get; set; }
        public string GenteCulturaNome { get; set; }
        public string DataEmissaoIso { get; set; }
    }

    public sealed class ResultadoCarta
    {
        public string Codigo { get; set; }
        public string Mensagem { get; set; }
        public IList<string> Lacunas { get; set; }
        public IDictionary<string, string> Dados { get; set; }
        public Guid? EmissaoId { get; set; }
        public bool EmissaoReaproveitada { get; set; }

        public bool Ok { get { return Codigo == CodigoResultado.Ok; } }

        public static ResultadoCarta Recusa(string codigo, string mensagem, IList<string> lacunas = null)
        {
            return new ResultadoCarta { Codigo = codigo, Mensagem = mensagem, Lacunas = lacunas };
        }

        public string ParaJson()
        {
            var sb = new StringBuilder("{\"codigo\":");
            Json.EscreverTexto(sb, Codigo);
            sb.Append(",\"mensagem\":");
            if (Mensagem == null) sb.Append("null"); else Json.EscreverTexto(sb, Mensagem);
            sb.Append(",\"lacunas\":[");
            if (Lacunas != null)
                for (var i = 0; i < Lacunas.Count; i++) { if (i > 0) sb.Append(','); Json.EscreverTexto(sb, Lacunas[i]); }
            sb.Append("],\"dados\":");
            if (Dados == null) sb.Append("null");
            else
            {
                sb.Append('{');
                var primeiro = true;
                foreach (var kv in Dados)
                {
                    if (!primeiro) sb.Append(',');
                    primeiro = false;
                    Json.EscreverTexto(sb, kv.Key); sb.Append(':');
                    if (kv.Value == null) sb.Append("null"); else Json.EscreverTexto(sb, kv.Value);
                }
                sb.Append('}');
            }
            sb.Append(",\"emissaoId\":");
            if (EmissaoId.HasValue) Json.EscreverTexto(sb, EmissaoId.Value.ToString("D")); else sb.Append("null");
            sb.Append(",\"emissaoReaproveitada\":").Append(EmissaoReaproveitada ? "true" : "false").Append('}');
            return sb.ToString();
        }
    }

    /// <summary>
    /// Regras de leitura e emissão. Toda verificação ocorre no servidor, no contexto do usuário:
    /// a interface apenas exibe o resultado.
    /// </summary>
    public sealed class ServicoCarta
    {
        public const int TamanhoMaximoTexto = 200;

        // Códigos de falta de privilégio do Dataverse tratados como "sem acesso".
        // A CONFIRMAR no DEV com um usuário sem papel de salário (teste T8).
        private static readonly HashSet<int> CodigosSemPrivilegio = new HashSet<int>
        {
            unchecked((int)0x80040220), // PrivilegeDenied
            unchecked((int)0x80048306), // PrincipalPrivilegeDenied (usuário sem prvRead...)
            unchecked((int)0x8004140F), // AttributePermissionReadIsMissing
        };

        private static readonly HashSet<int> CodigosDuplicidade = new HashSet<int>
        {
            unchecked((int)0x80040237), // DuplicateRecord
            unchecked((int)0x80060892), // DuplicateRecordEntityKey
        };

        private readonly Configuracao _cfg;
        private readonly IOrganizationService _usuario;
        private readonly IOrganizationService _sistema;
        private readonly Func<DateTime> _agoraUtc;
        private readonly Guid _usuarioId;

        /// <param name="usuarioId">Quem chama (gravado como emissor).</param>
        public ServicoCarta(Configuracao cfg, IOrganizationService usuario, IOrganizationService sistema, Func<DateTime> agoraUtc,
                            Guid usuarioId = default(Guid))
        {
            _cfg = cfg; _usuario = usuario; _sistema = sistema; _agoraUtc = agoraUtc; _usuarioId = usuarioId;
        }

        public ResultadoCarta ObterDados(Guid movimentacaoId)
        {
            Entity instantaneo;
            var r = Verificar(movimentacaoId, out instantaneo);
            return r ?? new ResultadoCarta { Codigo = CodigoResultado.Ok, Dados = Formatar(CapturaInstantaneo.DeEntidade(instantaneo), null) };
        }

        public ResultadoCarta Emitir(Guid movimentacaoId, string chaveIdempotencia, Signatarios s)
        {
            // 1. Entrada.
            Guid chave;
            if (!Guid.TryParse(chaveIdempotencia, out chave) || chave == Guid.Empty)
                return ResultadoCarta.Recusa(CodigoResultado.DadosInvalidos, "Chave de emissão inválida.");
            var erros = ValidarSignatarios(s);

            // 2. Situação atual da movimentação e acesso: sempre, mesmo em repetição.
            //    Uma repetição depois de um cancelamento NÃO pode liberar a impressão.
            Entity instantaneo;
            var recusa = Verificar(movimentacaoId, out instantaneo);
            if (recusa != null) return recusa;

            DataSomente dataEmissao;
            if (DataSomente.TentarLer(s == null ? null : s.DataEmissaoIso, out dataEmissao))
            {
                var aprovado = DataSomente.DeDataverse(instantaneo.GetAttributeValue<DateTime>(Esquema.Instantaneo.AprovadoEm), false, _cfg.Fuso());
                if (dataEmissao.CompareTo(aprovado) < 0) erros.Add("Data de emissão anterior à aprovação");
                var limite = DataSomente.DeDataverse(_agoraUtc().AddDays(366), false, _cfg.Fuso());
                if (dataEmissao.CompareTo(limite) > 0) erros.Add("Data de emissão mais de um ano no futuro");
            }
            if (erros.Count > 0) return ResultadoCarta.Recusa(CodigoResultado.DadosInvalidos, "Dados da emissão inválidos.", erros);

            var hash = instantaneo.GetAttributeValue<string>(Esquema.Instantaneo.Hash);
            var normal = Normalizar(s);

            // 3. Repetição com a mesma chave (resposta perdida, clique duplo).
            var existente = BuscarEmissao(chave);
            if (existente != null) return Reaproveitar(existente, instantaneo, normal, chave);

            // 4. Gravação pelo sistema, depois de todas as verificações de acesso feitas acima no
            //    contexto do usuário. A proteção da tabela só aceita criação feita assim.
            var e = new Entity(Esquema.Emissao.Entidade);
            e[Esquema.Emissao.Nome] = Truncar("Carta — " + instantaneo.GetAttributeValue<string>(Esquema.Instantaneo.ColaboradorNome) + " — " + dataEmissao.ParaIso(), 100);
            e[Esquema.Emissao.Instantaneo] = instantaneo.ToEntityReference();
            e[Esquema.Emissao.ChaveIdempotencia] = chave.ToString("D");
            e[Esquema.Emissao.LiderancaNome] = normal.LiderancaNome;
            e[Esquema.Emissao.LiderancaCargo] = normal.LiderancaCargo;
            e[Esquema.Emissao.GenteCulturaNome] = normal.GenteCulturaNome;
            e[Esquema.Emissao.DataEmissao] = dataEmissao.ParaDataverse();
            e[Esquema.Emissao.ModeloVersao] = instantaneo.GetAttributeValue<string>(Esquema.Instantaneo.ModeloVersao);
            e[Esquema.Emissao.HashInstantaneo] = hash;
            e[Esquema.Emissao.Situacao] = SituacaoEmissao.Emitida;
            if (_usuarioId != Guid.Empty)
            {
                e[Esquema.Emissao.EmissorId] = _usuarioId.ToString("D");
                e[Esquema.Emissao.EmissorNome] = LeituraValores.NomeDe(_sistema, new EntityReference("systemuser", _usuarioId), "fullname");
            }
            Guid id;
            try
            {
                id = _sistema.Create(e);
            }
            catch (FaultException<OrganizationServiceFault> f) when (CodigosDuplicidade.Contains(f.Detail.ErrorCode))
            {
                // Corrida entre duas chamadas com a mesma chave: a outra gravou primeiro.
                existente = BuscarEmissao(chave);
                if (existente == null) throw;
                return Reaproveitar(existente, instantaneo, normal, chave);
            }
            catch (FaultException<OrganizationServiceFault> f) when (CodigosSemPrivilegio.Contains(f.Detail.ErrorCode))
            {
                return ResultadoCarta.Recusa(CodigoResultado.SemAcesso, "Usuário sem permissão para registrar emissão de carta.");
            }

            return new ResultadoCarta
            {
                Codigo = CodigoResultado.Ok,
                EmissaoId = id,
                Dados = Formatar(CapturaInstantaneo.DeEntidade(instantaneo), normal),
            };
        }

        private ResultadoCarta Reaproveitar(Entity existente, Entity instantaneo, Signatarios normal, Guid chave)
        {
            var mesmo =
                existente.GetAttributeValue<EntityReference>(Esquema.Emissao.Instantaneo)?.Id == instantaneo.Id &&
                existente.GetAttributeValue<string>(Esquema.Emissao.LiderancaNome) == normal.LiderancaNome &&
                existente.GetAttributeValue<string>(Esquema.Emissao.LiderancaCargo) == normal.LiderancaCargo &&
                existente.GetAttributeValue<string>(Esquema.Emissao.GenteCulturaNome) == normal.GenteCulturaNome &&
                Iso(existente.GetAttributeValue<DateTime?>(Esquema.Emissao.DataEmissao)) == normal.DataEmissaoIso;
            if (!mesmo)
                return ResultadoCarta.Recusa(CodigoResultado.ChaveReutilizada,
                    "Esta chave de emissão já foi usada com outros dados. Reabra a prévia.");
            return new ResultadoCarta
            {
                Codigo = CodigoResultado.Ok,
                EmissaoId = existente.Id,
                EmissaoReaproveitada = true,
                Dados = Formatar(CapturaInstantaneo.DeEntidade(instantaneo), normal),
            };
        }

        /// <summary>Retorna null quando tudo está certo; caso contrário, a recusa.</summary>
        private ResultadoCarta Verificar(Guid movimentacaoId, out Entity instantaneo)
        {
            instantaneo = null;
            var m = _cfg.Movimentacao;
            Entity mov;
            try
            {
                mov = _usuario.Retrieve(m.Entidade, movimentacaoId, new ColumnSet(m.Status, "statecode"));
            }
            catch (FaultException<OrganizationServiceFault> f) when (CodigosSemPrivilegio.Contains(f.Detail.ErrorCode))
            {
                return ResultadoCarta.Recusa(CodigoResultado.SemAcesso, "Sem acesso à movimentação.");
            }
            if (!new CapturaInstantaneo(_cfg).Aprovada(mov))
                return ResultadoCarta.Recusa(CodigoResultado.MovimentoNaoAprovadoOuInativo,
                    "A movimentação não está aprovada e ativa. Não é possível emitir carta.");

            try
            {
                instantaneo = CapturaInstantaneo.BuscarPorMovimentacao(_usuario, movimentacaoId, new ColumnSet(true));
            }
            catch (FaultException<OrganizationServiceFault> f) when (CodigosSemPrivilegio.Contains(f.Detail.ErrorCode))
            {
                return ResultadoCarta.Recusa(CodigoResultado.SemAcesso, "Sem acesso aos dados das cartas.");
            }
            if (instantaneo == null)
                return ResultadoCarta.Recusa(CodigoResultado.SemInstantaneo,
                    "Não há dados históricos da aprovação para esta movimentação. É necessária a recuperação histórica.");

            if (instantaneo.GetAttributeValue<string>(Esquema.Instantaneo.Situacao) != SituacaoInstantaneo.Completo)
            {
                var texto = instantaneo.GetAttributeValue<string>(Esquema.Instantaneo.Lacunas) ?? "";
                return ResultadoCarta.Recusa(CodigoResultado.Pendente, "Dados históricos incompletos.",
                    new List<string>(texto.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries)));
            }

            // Segurança de coluna devolve nulo (não erro) para coluna protegida sem permissão.
            if (!instantaneo.Contains(Esquema.Instantaneo.SalarioAnterior) || instantaneo[Esquema.Instantaneo.SalarioAnterior] == null ||
                !instantaneo.Contains(Esquema.Instantaneo.SalarioNovo) || instantaneo[Esquema.Instantaneo.SalarioNovo] == null ||
                !instantaneo.Contains(Esquema.Instantaneo.Percentual) || instantaneo[Esquema.Instantaneo.Percentual] == null)
                return ResultadoCarta.Recusa(CodigoResultado.SemAcesso, "Sem acesso aos valores salariais desta movimentação.");

            var dados = CapturaInstantaneo.DeEntidade(instantaneo);
            if (dados.Hash() != instantaneo.GetAttributeValue<string>(Esquema.Instantaneo.Hash))
                return ResultadoCarta.Recusa(CodigoResultado.IntegridadeViolada,
                    "Os dados históricos não conferem com o registro da aprovação. Emissão bloqueada; acione o suporte.");
            if (dados.Lacunas().Count > 0)
                return ResultadoCarta.Recusa(CodigoResultado.Pendente, "Dados históricos incompletos.", dados.Lacunas());
            return null;
        }

        private Entity BuscarEmissao(Guid chave)
        {
            // Consulta como sistema: a chave é única no ambiente, mesmo para emissões de outros usuários.
            var q = new QueryExpression(Esquema.Emissao.Entidade) { ColumnSet = new ColumnSet(true), TopCount = 1 };
            q.Criteria.AddCondition(Esquema.Emissao.ChaveIdempotencia, ConditionOperator.Equal, chave.ToString("D"));
            var r = _sistema.RetrieveMultiple(q).Entities;
            return r.Count == 0 ? null : r[0];
        }

        private IDictionary<string, string> Formatar(DadosCarta d, Signatarios s)
        {
            var diferenca = d.SalarioNovo.Value - d.SalarioAnterior.Value;
            var aprovacao = DataSomente.DeDataverse(d.AprovadoEmUtc.Value, false, _cfg.Fuso());
            var r = new Dictionary<string, string>
            {
                { "tipo", d.Tipo },
                { "modeloVersao", d.ModeloVersao },
                { "colaboradorNome", d.ColaboradorNome },
                { "vigenciaExtenso", FormatacaoPtBr.DataPorExtenso(d.Vigencia.Value) },
                { "vigenciaCompetencia", FormatacaoPtBr.Competencia(d.Vigencia.Value) },
                { "salarioAnterior", FormatacaoPtBr.Moeda(d.SalarioAnterior.Value) },
                { "salarioAnteriorExtenso", FormatacaoPtBr.MoedaPorExtenso(d.SalarioAnterior.Value) },
                { "salarioNovo", FormatacaoPtBr.Moeda(d.SalarioNovo.Value) },
                { "salarioNovoExtenso", FormatacaoPtBr.MoedaPorExtenso(d.SalarioNovo.Value) },
                { "diferenca", FormatacaoPtBr.Moeda(diferenca) },
                { "diferencaExtenso", FormatacaoPtBr.MoedaPorExtenso(diferenca) },
                { "percentual", FormatacaoPtBr.Percentual(d.Percentual.Value) },
                { "cargoAnterior", d.CargoAnteriorNome },
                { "cargoNovo", d.CargoNovoNome },
                { "aprovacaoExtenso", FormatacaoPtBr.DataPorExtenso(aprovacao) },
                { "aprovadorNome", d.AprovadorNome },
            };
            if (s != null)
            {
                DataSomente de;
                DataSomente.TentarLer(s.DataEmissaoIso, out de);
                r["liderancaNome"] = s.LiderancaNome;
                r["liderancaCargo"] = s.LiderancaCargo;
                r["genteCulturaNome"] = s.GenteCulturaNome;
                r["dataEmissaoExtenso"] = FormatacaoPtBr.DataPorExtenso(de);
            }
            return r;
        }

        private static List<string> ValidarSignatarios(Signatarios s)
        {
            var erros = new List<string>();
            if (s == null) { erros.Add("Signatários não informados"); return erros; }
            Texto(erros, "Nome da liderança", s.LiderancaNome);
            Texto(erros, "Cargo da liderança", s.LiderancaCargo);
            Texto(erros, "Responsável de Gente e Cultura", s.GenteCulturaNome);
            DataSomente d;
            if (!DataSomente.TentarLer(s.DataEmissaoIso, out d)) erros.Add("Data de emissão inválida (use AAAA-MM-DD)");
            return erros;
        }

        private static void Texto(List<string> erros, string campo, string valor)
        {
            var v = Normalizar(valor);
            if (string.IsNullOrEmpty(v)) { erros.Add(campo + " não informado"); return; }
            if (v.Length > TamanhoMaximoTexto) erros.Add(campo + " excede " + TamanhoMaximoTexto + " caracteres");
            foreach (var c in v) if (char.IsControl(c)) { erros.Add(campo + " contém caracteres inválidos"); return; }
        }

        private static Signatarios Normalizar(Signatarios s)
        {
            return new Signatarios
            {
                LiderancaNome = Normalizar(s.LiderancaNome),
                LiderancaCargo = Normalizar(s.LiderancaCargo),
                GenteCulturaNome = Normalizar(s.GenteCulturaNome),
                DataEmissaoIso = s.DataEmissaoIso,
            };
        }

        private static string Normalizar(string v)
        {
            if (v == null) return null;
            var partes = v.Trim().Split(new[] { ' ', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return string.Join(" ", partes).Normalize(NormalizationForm.FormC);
        }

        private static string Iso(DateTime? d)
        {
            return d.HasValue ? new DataSomente(d.Value.Year, d.Value.Month, d.Value.Day).ParaIso() : null;
        }

        private static string Truncar(string s, int n) { return s.Length > n ? s.Substring(0, n) : s; }
    }
}
