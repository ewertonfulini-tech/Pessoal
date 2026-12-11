# IAS Pessoas — cartas de mérito e promoção (desenvolvimento para o DEV)

Implementação da proposta em `../cartas-analise-arquitetura.md`, adaptada ao esquema real do DEV
(levantamento somente leitura em 11/12/2026). Até agora nada foi gravado no DEV, e o PROD está fora do escopo.

## Conteúdo

| Pasta | O que é |
| --- | --- |
| `servidor/src/IasPessoas.Cartas` | Assembly de plug-ins (net462 para o Dataverse; net8.0 só para testes) |
| `servidor/testes` | Testes xUnit com um Dataverse simulado em memória |
| `web/` | Web resources da prévia e impressão (`iasp_cartamovimento.html/.js/.css`, `iasp_cartas.js`, `iasp_cartas_modelos.js`, logo `iasp_cartas_logo_ias.png`, fonte Barlow embutida em `iasp_cartas_fontes.css`, com licença OFL) e testes |
| `docs/modelos-oficiais/` | PDFs oficiais de mérito e promoção usados como referência de texto e layout |
| `docs/exemplos/` | Cartas geradas pela página com dados fictícios, para conferência |
| `docs/esquema-e-registro.md` | Tabelas, segurança, Custom APIs e etapas a criar no DEV |
| `docs/configuracao-exemplo.json` | Valor da variável de ambiente com os nomes reais do DEV |
| `docs/levantamento-dev-20261211.md` | Levantamento somente leitura do DEV |
| `web/integracao-resumo/` | Script que aplica a integração em `iasp_resumoorcamentario.html` (confere o SHA-256 do original) e testes |

## Como funciona

1. **Aprovação** (painel de aprovação direta do resumo orçamentário): a tela envia `iasp_AprovarMovimentoMerito` e `iasp_RegistrarDadosCarta` no mesmo lote OData atômico. O servidor confere a aprovação no histórico da verba e a coerência dos salários e grava o *instantâneo* imutável: nome, salários, percentual, cargos, aprovador, versão do modelo e hash SHA-256. Se algo não confere, nada é gravado, nem a aprovação. Promoção sem cargo anterior fica `Pendente`, com a lacuna nomeada; nenhum dado atual é usado para preencher a lacuna.
2. **Prévia**: `iasp_ObterDadosCarta` confere, no contexto do usuário, se a movimentação está aprovada e ativa, se o usuário tem acesso aos salários (tabela e segurança de coluna), se os dados estão completos e se o hash confere. Os valores já vêm formatados do servidor.
3. **Emissão**: `iasp_EmitirCarta` repete todas as verificações e grava a emissão com uma chave de idempotência. A página só libera a impressão depois da resposta `Ok`. Sem resposta, ela repete com a mesma chave. Uma recusa, inclusive por cancelamento ocorrido com a prévia aberta, não imprime.
4. **Cancelamento**: as emissões anteriores passam a `MovimentoCanceladoPosteriormente`. O sistema não pode recuperar papéis ou PDFs que já saíram dele.
5. **Proteção**: o instantâneo não aceita alteração nem exclusão, e a emissão só muda de situação pelo cancelamento. Criar registros só é possível pela aprovação ou pela emissão.

## Testes executados (nesta sessão, sem Dataverse)

| Conjunto | Comando | Resultado |
| --- | --- | --- |
| Servidor (xUnit, net8.0) | `dotnet test servidor/testes/IasPessoas.Cartas.Testes` | 99 aprovados |
| Cliente (Node) | `cd web && npm test` | 20 aprovados |
| Integração no resumo (Node, código da página gerada) | `cd web && RESUMO_HTML=<resumo gerado> npm run test:integracao` | 7 aprovados |
| Navegador (Playwright/Chromium, Web API simulada) | `cd web && npm run test:e2e` | 6 aprovados; PDF A4 de 1 página com nomes e cargos longos; posições do layout iguais às do PDF oficial (tolerância 1,5 pt) |
| Compilação para o Dataverse | `dotnet build ... -c Release -f net462 -p:SignAssembly=true` | sem avisos; referencia só .NET Framework e `Microsoft.Xrm.Sdk` |

Esses testes simulam o Dataverse e **não substituem** os testes de aceite no DEV (T1–T15 da análise).

## Pendências

1. **Conferência do RH** das cartas em `docs/exemplos/`. O texto, o logo, a fonte (Barlow), as cores e as posições seguem os PDFs oficiais. Diferenças intencionais: "R$" não se separa do valor na quebra de linha, e "[data]" na promoção usa a data completa por extenso ("1 de fevereiro de 2027"). A saudação usa o **nome completo** do colaborador como gravado na aprovação; se o RH preferir só o primeiro nome, é preciso definir a regra.
2. ~~Instalação no DEV~~ **Feita em 11/12/2026** com `instalacao/instalar_dev.py` (solução `IASPessoasOrcamento`). Resultados na seção 9 de `docs/esquema-e-registro.md`. A chave de assinatura (`.snk`) **não** fica no repositório; guarde-a em local privado para publicar novas versões do assembly.
3. **Movimentos já aprovados** (como o fictício de 11/12/2026): não têm dados de carta e aparecem como "Sem dados da aprovação". A recuperação histórica ainda não foi implementada.
4. Publicação em PROD: etapa separada, feita pela equipe, sem copiar dados fictícios do DEV.
