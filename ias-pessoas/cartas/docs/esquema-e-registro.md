# Cartas — esquema, Custom APIs e registro no IAS-PESSOAS-DEV

Roteiro para criar no **DEV** os componentes que o código espera. Nada disto foi criado no ambiente: esta sessão não tem acesso ao Dataverse.

## 1. Variável de ambiente

| Nome de esquema | Tipo | Valor |
| --- | --- | --- |
| `iasp_CartasConfiguracao` | JSON (ou Texto) | Conteúdo baseado em `configuracao-exemplo.json`, com os nomes lógicos **conferidos** no DEV |

Sem a variável, ou com algum item obrigatório faltando, as etapas falham com a mensagem `Cartas: Configuração incompleta: …`. Nenhum nome é adivinhado. Quando a etapa da movimentação está registrada, a aprovação também falha nesse caso, sem gravar nada pela metade. Por isso a variável deve ser criada **antes** do registro das etapas.

## 2. Tabela `iasp_cartainstantaneo` (Instantâneo da carta)

Propriedade: **organização** (recomendado: o acesso é controlado por papel, sem dono individual). Auditoria habilitada.

| Coluna | Tipo | Observação |
| --- | --- | --- |
| `iasp_name` | Texto 100 (principal) | Gerado |
| `iasp_movimentacaoid` | Pesquisa → tabela de movimentação | **Chave alternativa `iasp_chave_movimentacao`** |
| `iasp_tipo` | Texto 20 | `merito` / `promocao` |
| `iasp_cenarioref`, `iasp_cenarionome` | Texto 36 / 200 | |
| `iasp_colaboradorref`, `iasp_colaboradornome` | Texto 36 / 200 | Nome no momento da aprovação |
| `iasp_vigencia` | Data, comportamento **Somente data** | |
| `iasp_salarioanterior`, `iasp_salarionovo` | Decimal, 2 casas, até 999.999.999.999,99 | **Segurança de coluna** |
| `iasp_percentual` | Decimal, 4 casas | **Segurança de coluna** |
| `iasp_cargoanteriorref`, `iasp_cargoanteriornome` | Texto 36 / 200 | |
| `iasp_cargonovoref`, `iasp_cargonovonome` | Texto 36 / 200 | |
| `iasp_aprovadoem` | Data e hora, **Independente de fuso** (UTC) | |
| `iasp_aprovadorref`, `iasp_aprovadornome` | Texto 36 / 200 | |
| `iasp_solicitacao` | Texto 100 | |
| `iasp_modeloversao` | Texto 50 | |
| `iasp_origem` | Texto 30 | `Aprovacao` / `RecuperacaoHistorica` |
| `iasp_situacao` | Texto 20 | `Completo` / `Pendente` |
| `iasp_lacunas` | Várias linhas, 4000 | Uma lacuna por linha |
| `iasp_conteudo` | Várias linhas, 10000 | Conteúdo canônico (auditoria) |
| `iasp_hash` | Texto 64 | SHA-256 do conteúdo canônico |

## 3. Tabela `iasp_cartaemissao` (Emissão da carta)

Propriedade: organização. Auditoria habilitada.

| Coluna | Tipo | Observação |
| --- | --- | --- |
| `iasp_name` | Texto 100 (principal) | |
| `iasp_instantaneoid` | Pesquisa → `iasp_cartainstantaneo` | Comportamento de exclusão: **Restringir** |
| `iasp_chaveidempotencia` | Texto 36 | **Chave alternativa `iasp_chave_idempotencia`** |
| `iasp_liderancanome`, `iasp_liderancacargo`, `iasp_gentecultura` | Texto 200 | |
| `iasp_dataemissao` | Data, **Somente data** | |
| `iasp_modeloversao` | Texto 50 | |
| `iasp_hashinstantaneo` | Texto 64 | |
| `iasp_situacao` | Texto 40 | `Emitida` / `MovimentoCanceladoPosteriormente` |

Quem emitiu e quando: `createdby` / `createdon`.

## 4. Segurança

1. Descobrir como os salários da movimentação estão protegidos hoje (ponto I3 da análise).
2. Perfil de segurança de coluna (ex.: *Cartas — valores salariais*) com **leitura** em `iasp_salarioanterior`, `iasp_salarionovo` e `iasp_percentual`, atribuído **às mesmas equipes ou usuários** que leem salários na movimentação.
3. Papel do RH que emite: Leitura em `iasp_cartainstantaneo`; Leitura e Criação em `iasp_cartaemissao`; **sem** Gravação nem Exclusão em nenhuma das duas.
4. Quem não tem o perfil de coluna recebe `SemAcesso` (o servidor detecta o valor nulo devolvido pela segurança de coluna).

## 5. Custom APIs (ambas: ação, não vinculada, tipo de etapa *Síncrona*)

| Nome único | Plug-in | Parâmetros de entrada | Saída |
| --- | --- | --- | --- |
| `iasp_ObterDadosCarta` | `IasPessoas.Cartas.PluginObterDadosCarta` | `MovimentacaoId` (Guid) | `Resultado` (String) |
| `iasp_EmitirCarta` | `IasPessoas.Cartas.PluginEmitirCarta` | `MovimentacaoId` (Guid), `ChaveIdempotencia`, `LiderancaNome`, `LiderancaCargo`, `GenteCulturaNome`, `DataEmissao` (String) | `Resultado` (String) |

Privilégio de execução: o papel do RH. As APIs executam no contexto do **usuário chamador**; não configurar representação.

## 6. Assembly e etapas (Plug-in Registration Tool)

Assembly: `IasPessoas.Cartas` (net462, isolamento sandbox, assinado com a chave da organização). Separado da MeritGovernance: pode ser desativado sem tocar nas etapas existentes.

| Classe | Mensagem | Tabela | Estágio | Modo | Filtro | Imagens |
| --- | --- | --- | --- | --- | --- | --- |
| `PluginMovimentacao` | Update | movimentação | 40 pós-operação | **Síncrono** | coluna de status, `statecode` | `pre` e `post` com todas as colunas mapeadas |
| `PluginMovimentacao` | Create | movimentação | 40 pós-operação | **Síncrono** | — | `post` com todas as colunas mapeadas |
| `PluginProtecao` | Create, Update, Delete | `iasp_cartainstantaneo` | 10 pré-validação | Síncrono | — | — |
| `PluginProtecao` | Create, Update, Delete | `iasp_cartaemissao` | 10 pré-validação | Síncrono | — | — |

Ordem de execução da etapa de movimentação: **depois** das etapas da MeritGovernance no mesmo estágio, para capturar o estado final da aprovação.

## 7. Web resources

Todos no mesmo nível, para que os caminhos relativos funcionem:

| Nome | Tipo |
| --- | --- |
| `iasp_cartamovimento.html` | Página (HTML) |
| `iasp_cartamovimento.js`, `iasp_cartas.js`, `iasp_cartas_modelos.js` | Script (JScript) |
| `iasp_cartamovimento.css`, `iasp_cartas_fontes.css` | Folha de estilos (CSS); a segunda tem a fonte Barlow embutida (o Dataverse não aceita arquivos de fonte) |
| `iasp_cartas_logo_ias.png` | Formato PNG |

A fonte Barlow é distribuída sob a SIL Open Font License 1.1 (`web/iasp_cartas_barlow_OFL.txt`), que permite incluí-la na solução. Os arquivos de origem estão em `web/fontes/`; após trocá-los, regenerar com `node fontes/gerar-css.mjs`.

## 8. Itens que só o DEV confirma

- Que todos os caminhos de aprovação passam por Update/Create da movimentação (T12).
- Que as variáveis compartilhadas definidas na etapa pai chegam à etapa de pré-validação filha (`ParentContext.SharedVariables`). Se não chegarem, a criação do instantâneo é recusada e a aprovação falha de forma visível no primeiro teste.
- Os códigos de erro de privilégio usados para devolver `SemAcesso` (T8).
- O comportamento da coluna de vigência (`vigenciaSomenteData`).
