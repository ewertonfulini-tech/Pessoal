# IAS Pessoas — cartas de mérito e promoção (desenvolvimento para o DEV)

Implementação da proposta em `../cartas-analise-arquitetura.md`. **Não é um pacote instalável**:
nada foi criado, importado ou publicado em nenhum ambiente, e não houve acesso ao DEV nem ao PROD.

## Conteúdo

| Pasta | O que é |
| --- | --- |
| `servidor/src/IasPessoas.Cartas` | Assembly de plug-ins (net462 para o Dataverse; net8.0 só para testes) |
| `servidor/testes` | Testes xUnit com um Dataverse simulado em memória |
| `web/` | Web resources da prévia e impressão (`iasp_cartamovimento.html/.js/.css`, `iasp_cartas.js`, `iasp_cartas_modelos.js`, logo `iasp_cartas_logo_ias.png`, fonte Barlow embutida em `iasp_cartas_fontes.css`, com licença OFL) e testes |
| `docs/modelos-oficiais/` | PDFs oficiais de mérito e promoção usados como referência de texto e layout |
| `docs/exemplos/` | Cartas geradas pela página com dados fictícios, para conferência |
| `docs/esquema-e-registro.md` | Tabelas, segurança, Custom APIs e etapas a criar no DEV |
| `docs/configuracao-exemplo.json` | Modelo da variável de ambiente; todos os nomes estão como `A_CONFIRMAR` |

## Como funciona

1. **Aprovação** (qualquer caminho que mude o status da movimentação): uma etapa síncrona, na mesma transação, grava o *instantâneo* imutável com nome, salários, percentual, cargos, aprovador, versão do modelo e hash SHA-256. Se a gravação falhar, a aprovação é desfeita. Quando faltam dados, o instantâneo fica `Pendente`, com as lacunas nomeadas. A aprovação não é bloqueada e nenhum dado atual é usado para preencher a lacuna.
2. **Prévia**: `iasp_ObterDadosCarta` confere, no contexto do usuário, se a movimentação está aprovada e ativa, se o usuário tem acesso aos salários (tabela e segurança de coluna), se os dados estão completos e se o hash confere. Os valores já vêm formatados do servidor.
3. **Emissão**: `iasp_EmitirCarta` repete todas as verificações e grava a emissão com uma chave de idempotência. A página só libera a impressão depois da resposta `Ok`. Sem resposta, ela repete com a mesma chave. Uma recusa, inclusive por cancelamento ocorrido com a prévia aberta, não imprime.
4. **Cancelamento**: as emissões anteriores passam a `MovimentoCanceladoPosteriormente`. O sistema não pode recuperar papéis ou PDFs que já saíram dele.
5. **Proteção**: o instantâneo não aceita alteração nem exclusão, e a emissão só muda de situação pelo cancelamento. Criar registros só é possível pela aprovação ou pela emissão.

## Testes executados (nesta sessão, sem Dataverse)

| Conjunto | Comando | Resultado |
| --- | --- | --- |
| Servidor (xUnit, net8.0) | `dotnet test servidor/testes/IasPessoas.Cartas.Testes` | 90 aprovados |
| Cliente (Node) | `cd web && npm test` | 20 aprovados |
| Navegador (Playwright/Chromium, Web API simulada) | `cd web && npm run test:e2e` | 6 aprovados; PDF A4 de 1 página com nomes e cargos longos; posições do layout iguais às do PDF oficial (tolerância 1,5 pt) |
| Compilação para o Dataverse | `dotnet build servidor -c Release` | net462 e net8.0 sem avisos |

Esses testes simulam o Dataverse e **não substituem** os testes de aceite no DEV (T1–T15 da análise).

## Pendências antes de instalar no DEV

1. **Conferência do RH** das cartas em `docs/exemplos/`. O texto, o logo, a fonte (Barlow), as cores e as posições seguem os PDFs oficiais. Diferenças intencionais: "R$" não se separa do valor na quebra de linha, e "[data]" na promoção usa a data completa por extenso ("1 de fevereiro de 2027"). A saudação usa o **nome completo** do colaborador como gravado na aprovação; se o RH preferir só o primeiro nome, é preciso definir a regra.
2. **Nomes lógicos do esquema existente** (movimentação, colaborador, cargo, cenário, valores de status e tipo, escala do percentual) para preencher a variável de ambiente.
3. **Chave de assinatura (.snk)** da organização para compilar o assembly.
4. **Coluna Documento** em `iasp_resumoorcamentario.html`: o arquivo não estava disponível. A integração prevista usa `criarApi(...).situacoes(ids)` para mostrar "Imprimir carta" ou "Pendente" e abre `iasp_cartamovimento.html?id=<movimentação>`.
5. **Recuperação de registros antigos**: ainda não implementada; depende das evidências disponíveis (auditoria, ponto I7). Até lá, eles aparecem como "sem dados históricos" e não recebem carta.
6. Confirmar no DEV os pontos listados na seção 7 de `docs/esquema-e-registro.md`.
