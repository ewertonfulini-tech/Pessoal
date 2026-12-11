# Levantamento do IAS-PESSOAS-DEV — 11/12/2026 (somente leitura)

Feito pela Web API com o token do usuário. **Nenhuma alteração foi feita no ambiente.**

## Ambiente
- Organização `97c18dce-a3d4-f111-be88-002248e0aee9`; solução `IASPessoasOrcamento` 1.0.0.193 (não gerenciada); editor `IASPessoasPublisher`, prefixo `iasp`, prefixo de opções `89861`.
- `iasp_resumoorcamentario.html` publicado: SHA-256 `cf491a0e…6fd025` (igual ao do plano).

## Movimentação (`iasp_movimentosalarial`, propriedade de usuário, **auditoria desligada**)
| Dado | Coluna | Observação |
| --- | --- | --- |
| Situação | `iasp_situacaodomovimento` (texto) | Valores vistos: `Rascunho`, `Aprovado`; cancelamento grava `Cancelado` |
| Tipo | `iasp_tipodemovimento` (texto) | `Mérito`, `Promoção`, `Enquadramento` |
| Colaborador | `iasp_pessoa` → `iasp_pessoa` (nome: `iasp_nomedapessoaouvaga`) | |
| Cenário | `iasp_cenarioorcamentario` | |
| Vigência | `iasp_competencia` (data, **Local do usuário**) | Gravada como 00:00 UTC do dia pretendido; o próprio sistema a exibe com um dia a menos (01/02/2027 → 31/01/2027). Ler a parte de data em UTC. |
| Percentual | `iasp_percentualindividual` (pontos: 20 = 20%) | |
| Valor/novo salário | `iasp_valorabsoluto`, `iasp_novosalario` | **Vazios na movimentação aprovada** |
| Novo cargo | `iasp_novocargo` (texto) | |
| Salário anterior, cargo anterior, aprovador, data da aprovação | — | **Não existem na movimentação** |

Nenhuma coluna salarial tem segurança de coluna; a proteção é por papel.

## Aprovação (MeritGovernance, descompilada para leitura)
- Único caminho para `Aprovado`: Custom API `iasp_AprovarMovimentoMerito` (a etapa `MeritGuard`, pré-operação, recusa qualquer outro). Depois de aprovada, a movimentação só pode ser cancelada por `iasp_CancelarAprovacaoMerito` (situação `Cancelado`, `statecode` continua 0).
- A aprovação grava no `ledger` da política congelada: movimento, solicitação, aprovador, data/hora, custo incremental e versão revisada. **Não grava salários nem cargos.**
- O custo, o salário antes e o salário depois são calculados **na tela** (simulador) e só o custo é enviado ao servidor.
- O histórico da aba Evolução salarial (com antes/depois e cargos) é gravado **pela tela depois da aprovação**, em `iasp_versaodeplanejamento` ("IAS · Evolução salarial · <pessoa>"). Para a movimentação fictícia aprovada (`951103b7…`) **esse registro não existe**: a captura posterior não ocorreu.

## Consequência para as cartas
O plug-in previsto (instantâneo criado na mudança de situação) não tem de onde tirar salário anterior, novo salário e cargo anterior conferidos: esses valores só existem na tela no momento da aprovação. Recalculá-los no servidor exigiria reproduzir o simulador (dissídios, movimentos anteriores, projeções), com risco de divergir do que foi aprovado.
