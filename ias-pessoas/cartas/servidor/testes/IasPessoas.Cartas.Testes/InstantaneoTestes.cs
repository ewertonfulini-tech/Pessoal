using System;
using System.Linq;
using Microsoft.Xrm.Sdk;
using Xunit;

namespace IasPessoas.Cartas.Testes
{
    public class InstantaneoTestes
    {
        [Fact]
        public void Aprovacao_de_merito_cria_instantaneo_completo_com_dados_da_aprovacao()
        {
            var c = new Cenario();
            var mov = c.Movimentacao();
            c.Aprovar(mov);

            var i = c.Instantaneo(mov.Id);
            Assert.NotNull(i);
            Assert.Equal(SituacaoInstantaneo.Completo, i[Esquema.Instantaneo.Situacao]);
            Assert.Equal("PESSOA FICTICIA 001", i[Esquema.Instantaneo.ColaboradorNome]);
            Assert.Equal(10000m, i[Esquema.Instantaneo.SalarioAnterior]);
            Assert.Equal(12000m, i[Esquema.Instantaneo.SalarioNovo]);
            Assert.Equal(20m, i[Esquema.Instantaneo.Percentual]);
            Assert.Equal("merito-2027.1", i[Esquema.Instantaneo.ModeloVersao]);
            Assert.Equal("Ewerton (aprovador fictício)", i[Esquema.Instantaneo.AprovadorNome]);
            Assert.Equal("Cenário 2027", i[Esquema.Instantaneo.CenarioNome]);
            Assert.Equal(CapturaInstantaneo.DeEntidade(i).Hash(), i[Esquema.Instantaneo.Hash]);
        }

        [Fact]
        public void Promocao_guarda_texto_dos_cargos_e_nao_muda_com_renomeacao_posterior()
        {
            var c = new Cenario();
            var mov = c.Movimentacao(Cenario.TipoPromocao);
            c.Aprovar(mov);

            // Alteração posterior no cadastro (T4): renomear cargo e colaborador.
            c.Base.Tabela("teste_cargo")[c.CargoCoordenador]["teste_nome"] = "Gerente";
            c.Base.Tabela("teste_colaborador")[c.Colaborador]["teste_nome"] = "NOME ALTERADO";

            var r = c.Servico().ObterDados(mov.Id);
            Assert.True(r.Ok, r.Mensagem);
            Assert.Equal("Analista", r.Dados["cargoAnterior"]);
            Assert.Equal("Coordenadora de Programas Educacionais", r.Dados["cargoNovo"]);
            Assert.Equal("PESSOA FICTICIA 001", r.Dados["colaboradorNome"]);
            Assert.Equal("promocao-2027.1", r.Dados["modeloVersao"]);
        }

        [Fact]
        public void Aumento_posterior_em_outra_movimentacao_nao_altera_carta_anterior()
        {
            var c = new Cenario();
            var primeira = c.Movimentacao();
            c.Aprovar(primeira);
            var hash = (string)c.Instantaneo(primeira.Id)[Esquema.Instantaneo.Hash];

            var segunda = c.Movimentacao();
            segunda["teste_salarioanterior"] = new Money(12000m);
            segunda["teste_salarionovo"] = new Money(13200m);
            segunda["teste_percentual"] = 10m;
            c.Aprovar(segunda);

            Assert.Equal(hash, c.Instantaneo(primeira.Id)[Esquema.Instantaneo.Hash]);
            Assert.Equal("R$ 12.000,00", c.Servico().ObterDados(primeira.Id).Dados["salarioNovo"]);
            Assert.Equal("R$ 13.200,00", c.Servico().ObterDados(segunda.Id).Dados["salarioNovo"]);
        }

        [Fact]
        public void Promocao_sem_cargo_anterior_fica_pendente_sem_usar_cargo_atual_e_nao_bloqueia_aprovacao()
        {
            var c = new Cenario();
            var mov = c.Movimentacao(Cenario.TipoPromocao);
            mov.Attributes.Remove("teste_cargoanterior");
            c.Aprovar(mov);

            var i = c.Instantaneo(mov.Id);
            Assert.Equal(SituacaoInstantaneo.Pendente, i[Esquema.Instantaneo.Situacao]);
            Assert.Contains("Cargo anterior", (string)i[Esquema.Instantaneo.Lacunas]);
            Assert.Null(i.GetAttributeValue<string>(Esquema.Instantaneo.CargoAnteriorNome));

            var r = c.Servico().ObterDados(mov.Id);
            Assert.Equal(CodigoResultado.Pendente, r.Codigo);
            Assert.Contains("Cargo anterior", r.Lacunas);
        }

        [Fact]
        public void Percentual_incoerente_com_salarios_fica_pendente()
        {
            var c = new Cenario();
            var mov = c.Movimentacao();
            mov["teste_percentual"] = 15m; // 10.000 × 1,15 ≠ 12.000
            c.Aprovar(mov);
            var r = c.Servico().ObterDados(mov.Id);
            Assert.Equal(CodigoResultado.Pendente, r.Codigo);
            Assert.Contains(r.Lacunas, l => l.StartsWith("Percentual não corresponde"));
        }

        [Fact]
        public void Escala_em_fracao_e_convertida_para_pontos()
        {
            var c = new Cenario();
            var cfg = Configuracao.Ler(Cenario.ConfigJson.Replace("\"pontos\"", "\"fracao\""));
            var mov = c.Movimentacao();
            mov["teste_percentual"] = 0.2m;
            var d = new CapturaInstantaneo(cfg, c.Sistema).Montar(mov, c.Aprovador, c.Agora);
            Assert.Equal(20m, d.Percentual);
            Assert.Empty(d.Lacunas());
        }

        [Fact]
        public void Tipo_sem_carta_nao_cria_instantaneo()
        {
            var c = new Cenario();
            var mov = c.Movimentacao(Cenario.TipoOutro);
            c.Aprovar(mov);
            Assert.Null(c.Instantaneo(mov.Id));
        }

        [Fact]
        public void Atualizacao_sem_mudanca_de_status_nao_cria_instantaneo()
        {
            var c = new Cenario();
            var mov = c.Movimentacao();
            c.Atualizar(mov, m => m["teste_solicitacao"] = "SOL-0002");
            Assert.Null(c.Instantaneo(mov.Id));
        }

        [Fact]
        public void Reaprovacao_identica_nao_duplica_e_com_valores_diferentes_e_recusada()
        {
            var c = new Cenario();
            var mov = c.Movimentacao();
            c.Aprovar(mov);
            c.Cancelar(mov);
            c.Aprovar(mov);
            Assert.Single(c.Base.Tabela(Esquema.Instantaneo.Entidade));

            c.Cancelar(mov);
            var ex = Assert.Throws<InvalidPluginExecutionException>(() => c.Atualizar(mov, m =>
            {
                m["teste_salarionovo"] = new Money(12500m);
                m["teste_percentual"] = 25m;
                m["teste_status"] = new OptionSetValue(Cenario.StatusAprovado);
            }));
            Assert.Contains("nova movimentação", ex.Message);
            Assert.Single(c.Base.Tabela(Esquema.Instantaneo.Entidade));
        }

        [Fact]
        public void Movimentacao_criada_ja_aprovada_tambem_gera_instantaneo()
        {
            var c = new Cenario();
            var mov = c.Movimentacao(status: Cenario.StatusAprovado);
            var ctx = new ContextoFalso { MessageName = "Create", PrimaryEntityName = Cenario.Mov, InitiatingUserId = c.Aprovador, OperationCreatedOn = c.Agora };
            ctx.PostEntityImages["post"] = Base.Copiar(mov);
            new PluginMovimentacao().Execute(new Provedor(ctx, c.Usuario, c.Sistema));
            Assert.NotNull(c.Instantaneo(mov.Id));
        }

        [Fact]
        public void Etapa_registrada_errada_falha_em_vez_de_ignorar()
        {
            var c = new Cenario();
            var mov = c.Movimentacao();
            var ctx = new ContextoFalso { MessageName = "Update", PrimaryEntityName = Cenario.Mov, Mode = 1 };
            ctx.PreEntityImages["pre"] = Base.Copiar(mov);
            ctx.PostEntityImages["post"] = Base.Copiar(mov);
            Assert.Throws<InvalidPluginExecutionException>(() => new PluginMovimentacao().Execute(new Provedor(ctx, c.Usuario, c.Sistema)));

            ctx.Mode = 0;
            ctx.PreEntityImages.Clear();
            Assert.Throws<InvalidPluginExecutionException>(() => new PluginMovimentacao().Execute(new Provedor(ctx, c.Usuario, c.Sistema)));
        }

        [Fact]
        public void Falha_na_gravacao_do_instantaneo_propaga_erro_para_desfazer_a_aprovacao()
        {
            var c = new Cenario();
            var mov = c.Movimentacao();
            c.Base.AntesDeCriar = e => { if (e.LogicalName == Esquema.Instantaneo.Entidade) throw new InvalidPluginExecutionException("falha simulada"); };
            Assert.Throws<InvalidPluginExecutionException>(() => c.Aprovar(mov));
            // No Dataverse, a exceção numa etapa síncrona pós-operação desfaz a transação inteira (aprovação e consumo da verba).
        }

        [Fact]
        public void Conteudo_canonico_e_hash_sao_estaveis_e_sensiveis_a_mudancas()
        {
            var d = new DadosCarta
            {
                MovimentacaoId = Guid.Parse("951103b7-d875-24ea-8d37-fa7724013bba"),
                Tipo = TipoMovimento.Merito, ColaboradorId = "x", ColaboradorNome = "Nome \"com\" aspas <b>",
                Vigencia = new DataSomente(2027, 2, 1), SalarioAnterior = 10000m, SalarioNovo = 12000m, Percentual = 20m,
                AprovadoEmUtc = new DateTime(2026, 12, 11, 17, 22, 0, DateTimeKind.Utc), AprovadorId = "y", ModeloVersao = "m1",
                Origem = OrigemInstantaneo.Aprovacao,
            };
            var h1 = d.Hash();
            Assert.Equal(h1, d.Hash());
            Assert.Contains("\"salarioNovo\":12000.00", d.Canonico());
            Assert.Contains("\\u003cb\\u003e", d.Canonico());
            d.SalarioNovo = 12000.01m;
            Assert.NotEqual(h1, d.Hash());
        }

        [Fact]
        public void Configuracao_incompleta_falha_fechado()
        {
            var ex = Assert.Throws<ErroConfiguracao>(() => Configuracao.Ler("{\"movimentacao\":{\"entidade\":\"x\"}}"));
            Assert.Contains("movimentacao.status", ex.Message);
            Assert.Contains("escalaPercentual", ex.Message);
            Assert.Throws<ErroConfiguracao>(() => Configuracao.Ler("não é json"));
            Assert.Throws<ErroConfiguracao>(() => Configuracao.Ler(""));
        }
    }
}
