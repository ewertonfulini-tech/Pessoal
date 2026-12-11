# Cartas — esquema, Custom APIs e registro no IAS-PESSOAS-DEV

Roteiro para criar no **DEV** os componentes que o código espera. Os nomes do esquema existente foram conferidos no DEV em 11/12/2026 (somente leitura, ver `levantamento-dev-20261211.md`). Até a autorização da fase de gravação, nada disto existe no ambiente.

## 1. Variável de ambiente

| Nome de esquema | Tipo | Valor |
| --- | --- | --- |
| `iasp_CartasConfiguracao` | JSON (ou Texto) | Conteúdo de `configuracao-exemplo.json` (nomes reais do DEV) |

Sem a variável, ou com algum item obrigatório faltando, as etapas falham com a mensagem `Cartas: Configuração incompleta: …`. Nenhum nome é adivinhado. Como o registro dos dados da carta vai no mesmo lote da aprovação, a aprovação pela tela também falha nesse caso, sem gravar nada pela metade. Por isso a variável deve ser criada **antes** do registro das etapas.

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

## 5. Custom APIs (todas: ação, não vinculada, tipo de etapa *Síncrona*)

| Nome único | Plug-in | Parâmetros de entrada | Saída |
| --- | --- | --- | --- |
| `iasp_RegistrarDadosCarta` | `IasPessoas.Cartas.PluginRegistrarDadosCarta` | `PoliticaId`, `MovimentacaoId`, `SolicitacaoId` (Guid); `SalarioAnterior`, `SalarioNovo` (Decimal); `CargoAnterior` (String, opcional) | `Resultado` (String) |
| `iasp_ObterDadosCarta` | `IasPessoas.Cartas.PluginObterDadosCarta` | `MovimentacaoId` (Guid) | `Resultado` (String) |
| `iasp_EmitirCarta` | `IasPessoas.Cartas.PluginEmitirCarta` | `MovimentacaoId` (Guid), `ChaveIdempotencia`, `LiderancaNome`, `LiderancaCargo`, `GenteCulturaNome`, `DataEmissao` (String) | `Resultado` (String) |

`iasp_RegistrarDadosCarta` é enviada pela tela `iasp_resumoorcamentario.html` no **mesmo conjunto de alterações OData** (`$batch` com *changeset*) que `iasp_AprovarMovimentoMerito`. As duas são gravadas juntas ou nenhuma é gravada. A MeritGovernance não muda. Antes de gravar, o servidor confere:

- a movimentação está `Aprovado` e ativa;
- o JSON congelado da política tem o lançamento dessa movimentação com o mesmo `requestId`, sem cancelamento, feito pelo **próprio usuário** que chama e há no máximo `janelaRegistroMinutos` (15);
- ainda não existem dados de carta para a movimentação;
- os salários são coerentes com a movimentação: igual a `iasp_novosalario`, ou anterior × (1 + `iasp_percentualindividual`) com tolerância de R$ 0,05, ou anterior + `iasp_valorabsoluto`. O salário anterior não pode ser menor que `iasp_salariodereferencia`.

Nome, vigência, tipo, cargo novo, cenário, aprovador e data da aprovação vêm do servidor. Da tela vêm só os salários conferidos na competência e o cargo anterior do mês. Qualquer incoerência recusa o lote inteiro: a aprovação não acontece e a tela mostra o motivo. Em promoção sem cargo anterior, o registro é gravado como `Pendente` e a aprovação segue normalmente. Enquadramento devolve `TipoSemCarta` e não grava nada.

Privilégio de execução: nenhum (a regra "só quem aprovou" é conferida no servidor). `iasp_ObterDadosCarta` e `iasp_EmitirCarta` executam no contexto do **usuário chamador**; não configurar representação.

## 6. Assembly e etapas (Plug-in Registration Tool ou Web API)

Assembly: `IasPessoas.Cartas` (net462, isolamento sandbox, assinado com chave própria). Separado da MeritGovernance: pode ser desativado sem tocar nas etapas existentes.

| Classe | Mensagem | Tabela | Estágio | Modo | Filtro | Imagens |
| --- | --- | --- | --- | --- | --- | --- |
| `PluginMovimentacao` | Update | `iasp_movimentosalarial` | 40 pós-operação | **Síncrono** | `iasp_situacaodomovimento`, `statecode` | `pre` e `post` com `iasp_situacaodomovimento`, `statecode` |
| `PluginProtecao` | Create, Update, Delete | `iasp_cartainstantaneo` | 10 pré-validação | Síncrono | — | — |
| `PluginProtecao` | Create, Update, Delete | `iasp_cartaemissao` | 10 pré-validação | Síncrono | — | — |

`PluginMovimentacao` só trata o cancelamento: quando a movimentação sai de aprovada, as emissões existentes passam a `MovimentoCanceladoPosteriormente`.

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

- Que o Dataverse aceita as duas Custom APIs no mesmo *changeset* e desfaz as duas quando a segunda recusa (teste com dados fictícios: salário incoerente deve deixar a movimentação em `Proposta` e a verba sem consumo).
- Que as variáveis compartilhadas definidas na Custom API chegam à etapa de pré-validação da criação (`ParentContext.SharedVariables`). Se não chegarem, a criação é recusada e o primeiro teste falha de forma visível, sem aprovar.
- Os códigos de erro de privilégio usados para devolver `SemAcesso` (T8).
- Outros caminhos de aprovação (por exemplo, a tela de preparação de movimento) não enviam os dados da carta: a movimentação aprovada por eles aparece como "Sem dados da aprovação".
- O mesmo movimento não pode ser aprovado duas vezes na verba (o histórico rejeita repetição). Para testar de novo, use **outro** movimento fictício.
