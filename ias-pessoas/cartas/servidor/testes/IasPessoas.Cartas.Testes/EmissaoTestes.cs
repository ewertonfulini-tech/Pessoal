using System;
using System.Linq;
using Microsoft.Xrm.Sdk;
using Xunit;

namespace IasPessoas.Cartas.Testes
{
    public class EmissaoTestes
    {
        private static (Cenario c, Entity mov) Aprovada(string tipo = Cenario.TipoMerito)
        {
            var c = new Cenario();
            var mov = c.Movimentacao(tipo);
            c.Aprovar(mov);
            return (c, mov);
        }

        [Fact]
        public void Obter_dados_devolve_valores_formatados_da_aprovacao()
        {
            var (c, mov) = Aprovada();
            var r = c.Servico().ObterDados(mov.Id);
            Assert.True(r.Ok, r.Mensagem);
            Assert.Equal("merito", r.Dados["tipo"]);
            Assert.Equal("1 de fevereiro de 2027", r.Dados["vigenciaExtenso"]);
            Assert.Equal("02/2027", r.Dados["vigenciaCompetencia"]);
            Assert.Equal("R$ 10.000,00", r.Dados["salarioAnterior"]);
            Assert.Equal("R$ 12.000,00", r.Dados["salarioNovo"]);
            Assert.Equal("doze mil reais", r.Dados["salarioNovoExtenso"]);
            Assert.Equal("R$ 2.000,00", r.Dados["diferenca"]);
            Assert.Equal("dois mil reais", r.Dados["diferencaExtenso"]);
            Assert.Equal("20%", r.Dados["percentual"]);
            Assert.Equal("11 de dezembro de 2026", r.Dados["aprovacaoExtenso"]);
            Assert.False(r.Dados.ContainsKey("liderancaNome"));
        }

        [Fact]
        public void Emitir_registra_uma_emissao_com_signatarios()
        {
            var (c, mov) = Aprovada();
            var chave = Guid.NewGuid().ToString();
            var r = c.Servico().Emitir(mov.Id, chave, Cenario.Assinaturas());
            Assert.True(r.Ok, r.Mensagem);
            Assert.False(r.EmissaoReaproveitada);
            Assert.Equal("15 de janeiro de 2027", r.Dados["dataEmissaoExtenso"]);
            var e = Assert.Single(c.Base.Tabela(Esquema.Emissao.Entidade).Values);
            Assert.Equal(SituacaoEmissao.Emitida, e[Esquema.Emissao.Situacao]);
            Assert.Equal(c.Instantaneo(mov.Id)[Esquema.Instantaneo.Hash], e[Esquema.Emissao.HashInstantaneo]);
        }

        [Fact]
        public void Repeticao_com_a_mesma_chave_nao_duplica()
        {
            var (c, mov) = Aprovada();
            var chave = Guid.NewGuid().ToString();
            var r1 = c.Servico().Emitir(mov.Id, chave, Cenario.Assinaturas());
            var r2 = c.Servico().Emitir(mov.Id, chave, Cenario.Assinaturas());
            Assert.True(r2.Ok);
            Assert.True(r2.EmissaoReaproveitada);
            Assert.Equal(r1.EmissaoId, r2.EmissaoId);
            Assert.Single(c.Base.Tabela(Esquema.Emissao.Entidade));
        }

        [Fact]
        public void Repeticao_com_espacos_diferentes_e_tratada_como_a_mesma_emissao()
        {
            var (c, mov) = Aprovada();
            var chave = Guid.NewGuid().ToString();
            c.Servico().Emitir(mov.Id, chave, Cenario.Assinaturas());
            var s = Cenario.Assinaturas();
            s.LiderancaNome = "  Liderança   Fictícia ";
            Assert.True(c.Servico().Emitir(mov.Id, chave, s).EmissaoReaproveitada);
        }

        [Fact]
        public void Mesma_chave_com_outros_dados_e_recusada()
        {
            var (c, mov) = Aprovada();
            var chave = Guid.NewGuid().ToString();
            c.Servico().Emitir(mov.Id, chave, Cenario.Assinaturas());
            var s = Cenario.Assinaturas();
            s.LiderancaNome = "Outra pessoa";
            Assert.Equal(CodigoResultado.ChaveReutilizada, c.Servico().Emitir(mov.Id, chave, s).Codigo);
            Assert.Single(c.Base.Tabela(Esquema.Emissao.Entidade));
        }

        [Fact]
        public void Corrida_entre_duas_chamadas_com_a_mesma_chave_devolve_a_emissao_gravada()
        {
            var (c, mov) = Aprovada();
            var chave = Guid.NewGuid().ToString();
            var outra = true;
            // A chamada concorrente grava entre a consulta e a criação desta.
            c.Base.AntesDeCriar = e =>
            {
                if (!outra || e.LogicalName != Esquema.Emissao.Entidade) return;
                outra = false;
                var copia = Base.Copiar(e);
                c.Base.Inserir(copia);
            };
            var r = c.Servico().Emitir(mov.Id, chave, Cenario.Assinaturas());
            Assert.True(r.Ok, r.Mensagem);
            Assert.True(r.EmissaoReaproveitada);
            Assert.Single(c.Base.Tabela(Esquema.Emissao.Entidade));
        }

        [Fact]
        public void Duas_emissoes_legitimas_com_chaves_diferentes_sao_registradas()
        {
            var (c, mov) = Aprovada();
            Assert.True(c.Servico().Emitir(mov.Id, Guid.NewGuid().ToString(), Cenario.Assinaturas()).Ok);
            Assert.True(c.Servico().Emitir(mov.Id, Guid.NewGuid().ToString(), Cenario.Assinaturas("2027-01-20")).Ok);
            Assert.Equal(2, c.Base.Tabela(Esquema.Emissao.Entidade).Count);
        }

        [Fact]
        public void Cancelamento_antes_da_previa_bloqueia_leitura()
        {
            var (c, mov) = Aprovada();
            c.Cancelar(mov);
            Assert.Equal(CodigoResultado.MovimentoNaoAprovadoOuInativo, c.Servico().ObterDados(mov.Id).Codigo);
        }

        [Fact]
        public void Cancelamento_com_previa_aberta_bloqueia_emissao_inclusive_repeticao()
        {
            var (c, mov) = Aprovada();
            var chave = Guid.NewGuid().ToString();
            Assert.True(c.Servico().ObterDados(mov.Id).Ok); // prévia aberta
            Assert.True(c.Servico().Emitir(mov.Id, chave, Cenario.Assinaturas()).Ok);
            c.Cancelar(mov);
            // Resposta perdida + nova tentativa depois do cancelamento: não libera impressão.
            Assert.Equal(CodigoResultado.MovimentoNaoAprovadoOuInativo, c.Servico().Emitir(mov.Id, chave, Cenario.Assinaturas()).Codigo);
            Assert.Equal(CodigoResultado.MovimentoNaoAprovadoOuInativo, c.Servico().Emitir(mov.Id, Guid.NewGuid().ToString(), Cenario.Assinaturas()).Codigo);
        }

        [Fact]
        public void Cancelamento_marca_emissoes_anteriores()
        {
            var (c, mov) = Aprovada();
            c.Servico().Emitir(mov.Id, Guid.NewGuid().ToString(), Cenario.Assinaturas());
            c.Cancelar(mov);
            var e = Assert.Single(c.Base.Tabela(Esquema.Emissao.Entidade).Values);
            Assert.Equal(SituacaoEmissao.MovimentoCanceladoPosteriormente, e[Esquema.Emissao.Situacao]);
        }

        [Fact]
        public void Movimento_inativo_bloqueia()
        {
            var (c, mov) = Aprovada();
            c.Atualizar(mov, m => m["statecode"] = new OptionSetValue(1));
            Assert.Equal(CodigoResultado.MovimentoNaoAprovadoOuInativo, c.Servico().ObterDados(mov.Id).Codigo);
        }

        [Fact]
        public void Sem_instantaneo_registro_antigo_nao_usa_dados_atuais()
        {
            var c = new Cenario();
            var mov = c.Movimentacao(status: Cenario.StatusAprovado); // aprovada antes da implantação
            var r = c.Servico().ObterDados(mov.Id);
            Assert.Equal(CodigoResultado.SemInstantaneo, r.Codigo);
            Assert.Null(r.Dados);
        }

        [Fact]
        public void Seguranca_de_coluna_nos_salarios_nega_a_carta()
        {
            var (c, mov) = Aprovada();
            c.Usuario.ColunasOcultas.Add(Esquema.Instantaneo.SalarioNovo);
            var r = c.Servico().ObterDados(mov.Id);
            Assert.Equal(CodigoResultado.SemAcesso, r.Codigo);
            Assert.Null(r.Dados);
            Assert.Equal(CodigoResultado.SemAcesso, c.Servico().Emitir(mov.Id, Guid.NewGuid().ToString(), Cenario.Assinaturas()).Codigo);
            Assert.Empty(c.Base.Tabela(Esquema.Emissao.Entidade));
        }

        [Fact]
        public void Sem_privilegio_na_tabela_de_cartas_ou_na_movimentacao_nega()
        {
            var (c, mov) = Aprovada();
            c.Usuario.SemLeitura.Add(Esquema.Instantaneo.Entidade);
            Assert.Equal(CodigoResultado.SemAcesso, c.Servico().ObterDados(mov.Id).Codigo);
            c.Usuario.SemLeitura.Clear();
            c.Usuario.SemLeitura.Add(Cenario.Mov);
            Assert.Equal(CodigoResultado.SemAcesso, c.Servico().ObterDados(mov.Id).Codigo);
        }

        [Fact]
        public void Emissao_e_gravada_pelo_sistema_com_o_emissor_e_sem_acesso_de_leitura_nega()
        {
            var (c, mov) = Aprovada();
            c.Usuario.SemCriacao.Add(Esquema.Emissao.Entidade); // o usuário não precisa criar diretamente
            var r = new ServicoCarta(c.Config, c.Usuario, c.Sistema, () => c.Agora, c.Aprovador).Emitir(mov.Id, Guid.NewGuid().ToString(), Cenario.Assinaturas());
            Assert.True(r.Ok, r.Mensagem);
            var e = c.Base.Tabela(Esquema.Emissao.Entidade).Values.Single();
            Assert.Equal(c.Aprovador.ToString("D"), e[Esquema.Emissao.EmissorId]);
            Assert.Equal("Ewerton (aprovador fictício)", e[Esquema.Emissao.EmissorNome]);

            c.Usuario.SemLeitura.Add(Esquema.Instantaneo.Entidade);
            Assert.Equal(CodigoResultado.SemAcesso, c.Servico().Emitir(mov.Id, Guid.NewGuid().ToString(), Cenario.Assinaturas()).Codigo);
        }

        [Fact]
        public void Valor_adulterado_no_armazenamento_bloqueia_por_integridade()
        {
            var (c, mov) = Aprovada();
            var i = c.Base.Tabela(Esquema.Instantaneo.Entidade).Values.Single();
            i[Esquema.Instantaneo.SalarioNovo] = 15000m;
            Assert.Equal(CodigoResultado.IntegridadeViolada, c.Servico().ObterDados(mov.Id).Codigo);
        }

        [Theory]
        [InlineData("", "Cargo", "G&C", "2027-01-15")]
        [InlineData("Nome", "  ", "G&C", "2027-01-15")]
        [InlineData("Nome", "Cargo", null, "2027-01-15")]
        [InlineData("Nome", "Cargo", "G&C", "15/01/2027")]
        [InlineData("Nome", "Cargo", "G&C", "2026-12-10")] // antes da aprovação
        [InlineData("Nome", "Cargo", "G&C", "2028-12-31")] // mais de um ano à frente
        [InlineData("Nome\u0007", "Cargo", "G&C", "2027-01-15")]
        public void Dados_de_emissao_invalidos_sao_recusados(string lid, string cargo, string gc, string data)
        {
            var (c, mov) = Aprovada();
            var s = new Signatarios { LiderancaNome = lid, LiderancaCargo = cargo, GenteCulturaNome = gc, DataEmissaoIso = data };
            var r = c.Servico().Emitir(mov.Id, Guid.NewGuid().ToString(), s);
            Assert.Equal(CodigoResultado.DadosInvalidos, r.Codigo);
            Assert.NotEmpty(r.Lacunas);
            Assert.Empty(c.Base.Tabela(Esquema.Emissao.Entidade));
        }

        [Fact]
        public void Nome_longo_acima_do_limite_e_recusado()
        {
            var (c, mov) = Aprovada();
            var s = Cenario.Assinaturas();
            s.LiderancaCargo = new string('a', 201);
            Assert.Equal(CodigoResultado.DadosInvalidos, c.Servico().Emitir(mov.Id, Guid.NewGuid().ToString(), s).Codigo);
        }

        [Theory]
        [InlineData("")]
        [InlineData("abc")]
        [InlineData("00000000-0000-0000-0000-000000000000")]
        public void Chave_invalida_e_recusada(string chave)
        {
            var (c, mov) = Aprovada();
            Assert.Equal(CodigoResultado.DadosInvalidos, c.Servico().Emitir(mov.Id, chave, Cenario.Assinaturas()).Codigo);
        }

        [Fact]
        public void Resultado_json_e_valido_e_escapa_html()
        {
            var r = ResultadoCarta.Recusa("X", "a \"b\" <script>", new[] { "l1" });
            var json = r.ParaJson();
            using (var doc = System.Text.Json.JsonDocument.Parse(json))
            {
                Assert.Equal("a \"b\" <script>", doc.RootElement.GetProperty("mensagem").GetString());
            }
            Assert.DoesNotContain("<script>", json);
        }
    }

    public class ProtecaoTestes
    {
        private static Provedor Contexto(string msg, string entidade, Entity alvo = null, IPluginExecutionContext pai = null)
        {
            var c = new Cenario();
            var usuario = Guid.NewGuid();
            var ctx = new ContextoFalso { MessageName = msg, PrimaryEntityName = entidade, Stage = 20, ParentContext = pai, UserId = usuario,
                                          InitiatingUserId = usuario, OrganizationId = c.OrganizacaoId };
            if (alvo != null) ctx.InputParameters["Target"] = alvo;
            return new Provedor(ctx, c.Usuario, c.Sistema);
        }

        [Fact]
        public void Criacao_direta_de_instantaneo_e_recusada()
        {
            Assert.Throws<InvalidPluginExecutionException>(() =>
                new PluginProtecao().Execute(Contexto("Create", Esquema.Instantaneo.Entidade, new Entity(Esquema.Instantaneo.Entidade))));
        }

        [Fact]
        public void Criacao_originada_pela_aprovacao_e_aceita()
        {
            var pai = new ContextoFalso();
            pai.SharedVariables[Esquema.MarcadorOrigem] = "aprovacao";
            new PluginProtecao().Execute(Contexto("Create", Esquema.Instantaneo.Entidade, new Entity(Esquema.Instantaneo.Entidade), pai));
        }

        [Fact]
        public void Criacao_e_mudanca_de_situacao_pelo_servico_do_sistema_sao_aceitas()
        {
            var p = Contexto("Create", Esquema.Instantaneo.Entidade, new Entity(Esquema.Instantaneo.Entidade));
            p.Contexto.UserId = p.Contexto.InitiatingUserId = Cenario.UsuarioSistema; // como no DEV: os dois viram SYSTEM
            new PluginProtecao().Execute(p);
            var q = Contexto("Create", Esquema.Emissao.Entidade, new Entity(Esquema.Emissao.Entidade));
            Assert.Throws<InvalidPluginExecutionException>(() => new PluginProtecao().Execute(q));
            q.Contexto.UserId = Guid.NewGuid(); // outro usuário qualquer (ex.: representação) não basta
            Assert.Throws<InvalidPluginExecutionException>(() => new PluginProtecao().Execute(q));
            q.Contexto.UserId = q.Contexto.InitiatingUserId = Cenario.UsuarioSistema;
            new PluginProtecao().Execute(q);

            var alvo = new Entity(Esquema.Emissao.Entidade, Guid.NewGuid()) { [Esquema.Emissao.Situacao] = "x" };
            var u = Contexto("Update", Esquema.Emissao.Entidade, alvo);
            Assert.Throws<InvalidPluginExecutionException>(() => new PluginProtecao().Execute(u));
            u.Contexto.UserId = Cenario.UsuarioSistema;
            new PluginProtecao().Execute(u);
            alvo[Esquema.Emissao.LiderancaNome] = "outro";
            Assert.Throws<InvalidPluginExecutionException>(() => new PluginProtecao().Execute(u));
        }

        [Fact]
        public void Instantaneo_nao_pode_ser_alterado_nem_com_marcador()
        {
            var pai = new ContextoFalso();
            pai.SharedVariables[Esquema.MarcadorOrigem] = "aprovacao";
            var alvo = new Entity(Esquema.Instantaneo.Entidade, Guid.NewGuid()) { [Esquema.Instantaneo.SalarioNovo] = 1m };
            var ex = Assert.Throws<InvalidPluginExecutionException>(() =>
                new PluginProtecao().Execute(Contexto("Update", Esquema.Instantaneo.Entidade, alvo, pai)));
            Assert.Contains(Esquema.Instantaneo.SalarioNovo, ex.Message);
        }

        [Fact]
        public void Emissao_so_muda_situacao_pelo_cancelamento()
        {
            var alvo = new Entity(Esquema.Emissao.Entidade, Guid.NewGuid()) { [Esquema.Emissao.Situacao] = "x" };
            Assert.Throws<InvalidPluginExecutionException>(() => new PluginProtecao().Execute(Contexto("Update", Esquema.Emissao.Entidade, alvo)));

            var pai = new ContextoFalso();
            pai.SharedVariables[Esquema.MarcadorOrigem] = "cancelamento";
            new PluginProtecao().Execute(Contexto("Update", Esquema.Emissao.Entidade, alvo, pai));

            alvo[Esquema.Emissao.LiderancaNome] = "outro";
            Assert.Throws<InvalidPluginExecutionException>(() => new PluginProtecao().Execute(Contexto("Update", Esquema.Emissao.Entidade, alvo, pai)));
        }

        [Fact]
        public void Exclusao_e_recusada()
        {
            Assert.Throws<InvalidPluginExecutionException>(() => new PluginProtecao().Execute(Contexto("Delete", Esquema.Instantaneo.Entidade)));
            Assert.Throws<InvalidPluginExecutionException>(() => new PluginProtecao().Execute(Contexto("Delete", Esquema.Emissao.Entidade)));
        }
    }

    public class CustomApiTestes
    {
        [Fact]
        public void Emitir_pela_custom_api_devolve_json_e_marca_origem()
        {
            var c = new Cenario();
            var mov = c.Movimentacao();
            c.Aprovar(mov);
            var ctx = new ContextoFalso { MessageName = "iasp_EmitirCarta", Stage = 30 };
            ctx.InputParameters["MovimentacaoId"] = mov.Id;
            ctx.InputParameters["ChaveIdempotencia"] = Guid.NewGuid().ToString();
            ctx.InputParameters["LiderancaNome"] = "L";
            ctx.InputParameters["LiderancaCargo"] = "C";
            ctx.InputParameters["GenteCulturaNome"] = "G";
            ctx.InputParameters["DataEmissao"] = "2027-01-15";
            new PluginEmitirCarta().Execute(new Provedor(ctx, c.Usuario, c.Sistema));
            Assert.True(ctx.SharedVariables.ContainsKey(Esquema.MarcadorOrigem));
            using (var doc = System.Text.Json.JsonDocument.Parse((string)ctx.OutputParameters["Resultado"]))
            {
                Assert.Equal("Ok", doc.RootElement.GetProperty("codigo").GetString());
                Assert.Equal("R$ 12.000,00", doc.RootElement.GetProperty("dados").GetProperty("salarioNovo").GetString());
            }
        }

        [Fact]
        public void Configuracao_ausente_vira_erro_claro_do_plugin()
        {
            var c = new Cenario();
            c.Base.Tabela("environmentvariabledefinition").Clear();
            var ctx = new ContextoFalso { MessageName = "iasp_ObterDadosCarta", Stage = 30 };
            ctx.InputParameters["MovimentacaoId"] = Guid.NewGuid();
            var ex = Assert.Throws<InvalidPluginExecutionException>(() => new PluginObterDadosCarta().Execute(new Provedor(ctx, c.Usuario, c.Sistema)));
            Assert.Contains(ProvedorConfiguracao.VariavelAmbiente, ex.Message);
        }
    }
}
