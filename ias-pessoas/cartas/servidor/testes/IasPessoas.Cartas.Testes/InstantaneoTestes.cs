using System;
using System.Linq;
using Microsoft.Xrm.Sdk;
using Xunit;

namespace IasPessoas.Cartas.Testes
{
    public class InstantaneoTestes
    {
        [Fact]
        public void Aprovacao_de_merito_registra_instantaneo_completo_com_dados_do_servidor()
        {
            var c = new Cenario();
            var mov = c.Movimentacao();
            var ctx = c.Aprovar(mov);

            var i = c.Instantaneo(mov.Id);
            Assert.NotNull(i);
            Assert.Equal(SituacaoInstantaneo.Completo, i[Esquema.Instantaneo.Situacao]);
            Assert.Equal("PESSOA FICTICIA 001", i[Esquema.Instantaneo.ColaboradorNome]);
            Assert.Equal(10000m, i[Esquema.Instantaneo.SalarioAnterior]);
            Assert.Equal(12000m, i[Esquema.Instantaneo.SalarioNovo]);
            Assert.Equal(20m, i[Esquema.Instantaneo.Percentual]);
            Assert.Equal("merito-2027.1", i[Esquema.Instantaneo.ModeloVersao]);
            Assert.Equal("Ewerton (aprovador fictício)", i[Esquema.Instantaneo.AprovadorNome]);
            Assert.Equal(c.Aprovador.ToString("D"), i[Esquema.Instantaneo.AprovadorId]);
            Assert.Equal(c.Solicitacoes[mov.Id].ToString("D"), i[Esquema.Instantaneo.Solicitacao]);
            Assert.Equal(new DateTime(2026, 12, 11, 17, 21, 59, DateTimeKind.Utc), i[Esquema.Instantaneo.AprovadoEm]);
            Assert.Equal("Cenário 2027", i[Esquema.Instantaneo.CenarioNome]);
            Assert.Equal(CapturaInstantaneo.DeEntidade(i).Hash(), i[Esquema.Instantaneo.Hash]);
            Assert.True(ctx.SharedVariables.ContainsKey(Esquema.MarcadorOrigem));
            Assert.Contains("\"codigo\":\"Registrado\"", (string)ctx.OutputParameters["Resultado"]);
        }

        [Fact]
        public void Competencia_gravada_00h_utc_vira_o_mesmo_dia_na_carta()
        {
            var c = new Cenario();
            var mov = c.Movimentacao();
            c.Aprovar(mov);
            var r = c.Servico().ObterDados(mov.Id);
            Assert.True(r.Ok, r.Mensagem);
            Assert.Equal("1 de fevereiro de 2027", r.Dados["vigenciaExtenso"]);
            Assert.Equal("02/2027", r.Dados["vigenciaCompetencia"]);
        }

        [Fact]
        public void Promocao_guarda_texto_dos_cargos_e_nome_e_nao_muda_com_alteracao_posterior()
        {
            var c = new Cenario();
            var mov = c.Movimentacao(Cenario.TipoPromocao);
            c.Aprovar(mov);

            c.Base.Tabela(Cenario.Mov)[mov.Id]["iasp_novocargo"] = "Gerente";
            c.Base.Tabela("iasp_pessoa")[c.Colaborador]["iasp_nomedapessoaouvaga"] = "NOME ALTERADO";

            var r = c.Servico().ObterDados(mov.Id);
            Assert.True(r.Ok, r.Mensagem);
            Assert.Equal("Analista", r.Dados["cargoAnterior"]);
            Assert.Equal("Coordenadora de Programas Educacionais", r.Dados["cargoNovo"]);
            Assert.Equal("PESSOA FICTICIA 001", r.Dados["colaboradorNome"]);
            Assert.Equal("promocao-2027.1", r.Dados["modeloVersao"]);
        }

        [Fact]
        public void Promocao_sem_cargo_anterior_fica_pendente_sem_usar_cargo_atual_e_nao_bloqueia_aprovacao()
        {
            var c = new Cenario();
            var mov = c.Movimentacao(Cenario.TipoPromocao);
            c.Aprovar(mov, cargoAnterior: "   ");

            var i = c.Instantaneo(mov.Id);
            Assert.Equal(SituacaoInstantaneo.Pendente, i[Esquema.Instantaneo.Situacao]);
            Assert.Contains("Cargo anterior", (string)i[Esquema.Instantaneo.Lacunas]);
            var r = c.Servico().ObterDados(mov.Id);
            Assert.Equal(CodigoResultado.Pendente, r.Codigo);
        }

        [Fact]
        public void Aumento_posterior_em_outra_movimentacao_nao_altera_carta_anterior()
        {
            var c = new Cenario();
            var primeira = c.Movimentacao();
            c.Aprovar(primeira);
            var hash = (string)c.Instantaneo(primeira.Id)[Esquema.Instantaneo.Hash];

            var segunda = c.Movimentacao();
            segunda["iasp_percentualindividual"] = 10m;
            segunda["iasp_competencia"] = new DateTime(2027, 6, 1, 0, 0, 0, DateTimeKind.Utc);
            c.Aprovar(segunda, 12000m, 13200m);

            Assert.Equal(hash, c.Instantaneo(primeira.Id)[Esquema.Instantaneo.Hash]);
            Assert.Equal("R$ 12.000,00", c.Servico().ObterDados(primeira.Id).Dados["salarioNovo"]);
            Assert.Equal("R$ 13.200,00", c.Servico().ObterDados(segunda.Id).Dados["salarioNovo"]);
        }

        [Fact]
        public void Novo_salario_explicito_e_aumento_em_valor_geram_percentual_derivado()
        {
            var c = new Cenario();
            var a = c.Movimentacao();
            a["iasp_percentualindividual"] = 0m;
            a["iasp_novosalario"] = new Money(10833.33m);
            c.Aprovar(a, 10000m, 10833.33m);
            Assert.Equal(8.33m, c.Instantaneo(a.Id)[Esquema.Instantaneo.Percentual]);
            Assert.Equal(SituacaoInstantaneo.Completo, c.Instantaneo(a.Id)[Esquema.Instantaneo.Situacao]);

            var b = c.Movimentacao();
            b.Attributes.Remove("iasp_percentualindividual");
            b["iasp_valorabsoluto"] = new Money(1500m);
            b["iasp_competencia"] = new DateTime(2027, 7, 1, 0, 0, 0, DateTimeKind.Utc);
            c.Aprovar(b, 10000m, 11500m);
            Assert.Equal(15m, c.Instantaneo(b.Id)[Esquema.Instantaneo.Percentual]);
        }

        [Theory]
        [InlineData(10000, 12500, "percentual")]       // 20% de 10.000 não é 12.500
        [InlineData(12000, 10000, "maior que o anterior")]
        [InlineData(9000, 10800, "salário de referência")] // abaixo dos 9.500 do cadastro
        [InlineData(10000.001, 12000, "duas casas")]
        public void Valores_incoerentes_recusam_e_desfazem_a_aprovacao(double anterior, double novo, string motivo)
        {
            var c = new Cenario();
            var mov = c.Movimentacao();
            c.AprovarNativo(mov);
            var ex = Assert.Throws<InvalidPluginExecutionException>(() => c.Registrar(c.Entrada(mov, (decimal)anterior, (decimal)novo)));
            Assert.Contains(motivo, ex.Message);
            Assert.Null(c.Instantaneo(mov.Id));
        }

        [Fact]
        public void Novo_salario_diferente_do_gravado_e_recusado()
        {
            var c = new Cenario();
            var mov = c.Movimentacao();
            mov["iasp_novosalario"] = new Money(11000m);
            c.AprovarNativo(mov);
            var ex = Assert.Throws<InvalidPluginExecutionException>(() => c.Registrar(c.Entrada(mov, 10000m, 12000m)));
            Assert.Contains("difere do gravado", ex.Message);
        }

        [Fact]
        public void Sem_aprovacao_nativa_nao_registra()
        {
            var c = new Cenario();
            var mov = c.Movimentacao();
            c.Solicitacoes[mov.Id] = Guid.NewGuid();
            var ex = Assert.Throws<InvalidPluginExecutionException>(() => c.Registrar(c.Entrada(mov)));
            Assert.Contains("não está aprovada", ex.Message);

            mov["iasp_situacaodomovimento"] = Cenario.StatusAprovado; // aprovada sem lançamento na verba
            ex = Assert.Throws<InvalidPluginExecutionException>(() => c.Registrar(c.Entrada(mov)));
            Assert.Contains("não encontrada no registro da verba", ex.Message);
        }

        [Fact]
        public void Outra_solicitacao_outro_usuario_ou_aprovacao_antiga_sao_recusados()
        {
            var c = new Cenario();
            var mov = c.Movimentacao();
            c.AprovarNativo(mov);
            var outra = c.Entrada(mov);
            outra.SolicitacaoId = Guid.NewGuid();
            Assert.Contains("solicitação não corresponde", Assert.Throws<InvalidPluginExecutionException>(() => c.Registrar(outra)).Message);
            Assert.Contains("quem aprovou", Assert.Throws<InvalidPluginExecutionException>(() => c.Registrar(c.Entrada(mov), Guid.NewGuid())).Message);

            var antiga = c.Movimentacao();
            c.AprovarNativo(antiga, em: c.Agora.AddHours(-2));
            Assert.Contains("não é desta operação", Assert.Throws<InvalidPluginExecutionException>(() => c.Registrar(c.Entrada(antiga))).Message);
            Assert.Null(c.Instantaneo(mov.Id));
            Assert.Null(c.Instantaneo(antiga.Id));
        }

        [Fact]
        public void Aprovacao_cancelada_na_verba_nao_registra()
        {
            var c = new Cenario();
            var mov = c.Movimentacao();
            c.AprovarNativo(mov);
            c.Cancelar(mov);
            mov["iasp_situacaodomovimento"] = Cenario.StatusAprovado; // estado forçado para isolar a regra
            Assert.Contains("foi cancelada", Assert.Throws<InvalidPluginExecutionException>(() => c.Registrar(c.Entrada(mov))).Message);
        }

        [Fact]
        public void Segundo_registro_para_a_mesma_movimentacao_e_recusado()
        {
            var c = new Cenario();
            var mov = c.Movimentacao();
            c.Aprovar(mov);
            var ex = Assert.Throws<InvalidPluginExecutionException>(() => c.Registrar(c.Entrada(mov)));
            Assert.Contains("já existem dados", ex.Message);
            Assert.Single(c.Base.Tabela(Esquema.Instantaneo.Entidade));
        }

        [Fact]
        public void Tipo_sem_carta_nao_cria_instantaneo_nem_bloqueia()
        {
            var c = new Cenario();
            var mov = c.Movimentacao(Cenario.TipoOutro);
            var ctx = c.Aprovar(mov);
            Assert.Null(c.Instantaneo(mov.Id));
            Assert.Contains("TipoSemCarta", (string)ctx.OutputParameters["Resultado"]);
        }

        [Fact]
        public void Situacao_e_tipo_comparados_sem_diferenciar_maiusculas_e_opcao_numerica_aceita()
        {
            var c = new Cenario();
            var captura = new CapturaInstantaneo(c.Config);
            var e = new Entity(Cenario.Mov);
            e["iasp_situacaodomovimento"] = " aprovado ";
            e["iasp_tipodemovimento"] = "PROMOÇÃO";
            Assert.True(captura.Aprovada(e));
            Assert.Equal(TipoMovimento.Promocao, captura.Tipo(e));
            e["statecode"] = new OptionSetValue(1);
            Assert.False(captura.Aprovada(e));
            e["iasp_situacaodomovimento"] = "Proposta";
            e["statecode"] = new OptionSetValue(0);
            Assert.False(captura.Aprovada(e));
        }

        [Fact]
        public void Atualizacao_sem_mudanca_de_situacao_nao_altera_emissoes()
        {
            var c = new Cenario();
            var mov = c.Movimentacao();
            c.Aprovar(mov);
            c.Servico().Emitir(mov.Id, Guid.NewGuid().ToString(), Cenario.Assinaturas());
            c.Atualizar(mov, m => m["iasp_justificativa"] = "texto");
            Assert.All(c.Base.Tabela(Esquema.Emissao.Entidade).Values,
                e => Assert.Equal(SituacaoEmissao.Emitida, e[Esquema.Emissao.Situacao]));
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

            ctx.MessageName = "Create";
            Assert.Throws<InvalidPluginExecutionException>(() => new PluginMovimentacao().Execute(new Provedor(ctx, c.Usuario, c.Sistema)));
        }

        [Fact]
        public void Falha_na_gravacao_do_instantaneo_propaga_erro_para_desfazer_a_aprovacao()
        {
            var c = new Cenario();
            var mov = c.Movimentacao();
            c.Base.AntesDeCriar = e => { if (e.LogicalName == Esquema.Instantaneo.Entidade) throw new InvalidPluginExecutionException("falha simulada"); };
            Assert.Throws<InvalidPluginExecutionException>(() => c.Aprovar(mov));
            // No Dataverse, a exceção dentro do conjunto de alterações desfaz o lote inteiro (aprovação e consumo da verba).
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
            Assert.Contains("politica", ex.Message);
            Assert.Contains("escalaPercentual", ex.Message);
            Assert.Throws<ErroConfiguracao>(() => Configuracao.Ler("não é json"));
            Assert.Throws<ErroConfiguracao>(() => Configuracao.Ler(""));
            Assert.Throws<ErroConfiguracao>(() => Configuracao.Ler(Cenario.ConfigJson.Replace("\"fusoNegocio\"", "\"janelaRegistroMinutos\": 0, \"fusoNegocio\"")));
        }

        [Fact]
        public void Configuracao_de_exemplo_do_repositorio_e_valida()
        {
            var caminho = System.IO.Path.Combine(AppContext.BaseDirectory, "configuracao-exemplo.json");
            var cfg = Configuracao.Ler(System.IO.File.ReadAllText(caminho));
            Assert.Equal("iasp_movimentosalarial", cfg.Movimentacao.Entidade);
            Assert.Contains("Aprovado", cfg.Movimentacao.StatusAprovado);
        }
    }
}
