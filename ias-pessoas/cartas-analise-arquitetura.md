# IAS Pessoas — cartas de mérito e promoção: análise e proposta de arquitetura

Elaborado em 11 de dezembro de 2026, a partir do plano DEV→PROD e da lista de referências de mesma data.
Esta análise **não gerou nem aplicou código**, não alterou permissões e não publicou nada. PROD não foi acessado.

## 0. Restrições encontradas nesta análise

| Ação tentada | Ferramenta | Resultado literal | Tipo | Alterado? |
| --- | --- | --- | --- | --- |
| Ler a API do IAS-PESSOAS-DEV (`org1c6b9b0b.crm2.dynamics.com/api/data/v9.2/`) sem credencial, só para verificar alcance | `curl` | `curl: (56) CONNECT tunnel failed, response 403` — proxy: `connect_rejected, HTTP 403 (this session's network settings don't allow this host)` | Bloqueio de rede do ambiente desta sessão (não é falta de permissão no Dataverse nem recusa de segurança) | Nada |
| Abrir os ZIPs e PDFs indicados | — | Os links apontam para uma biblioteca autenticada de outra ferramenta; os arquivos não foram anexados a esta sessão | Arquivo indisponível | Nada |
| Procurar o código no repositório desta sessão | `git`, `find` | O repositório contém apenas `README.md` | Código ausente | Nada |

**Consequência:** nenhum ponto do item 5 do briefing (captura na aprovação, caminhos de aprovação, permissões) pôde ser conferido no código ou na configuração. Tudo abaixo é **proposta a validar**, não constatação. Onde cito nomes de componentes existentes, eles vêm do plano; nomes de componentes novos são sugestões.

## 1. Diagnóstico

### O que existe (segundo o plano, não reconferido aqui)

- Congelamento da verba e aprovação de mérito funcionando no DEV (DLL MeritGovernance 1.0.0.194, nove etapas síncronas, quatro pré-imagens, três APIs, controle de concorrência).
- Aba Evolução salarial na ficha (36 testes do histórico) e correção do congelamento (19 testes).
- Checkpoint inicial das cartas: textos extraídos dos modelos, validação inicial de elegibilidade e testes unitários — **não instalável**.
- Modelos oficiais em PDF (mérito e promoção).

### O que falta

1. **Instantâneo histórico imutável** por movimentação. O plano indica que a aprovação grava responsável, data, versão e consumo da verba, mas não salários/cargos/nome do momento da aprovação.
2. **Garantia de captura em todos os caminhos de aprovação**, na mesma transação da aprovação.
3. **Registro de emissão** (quem emitiu, quando, signatários, modelo), com idempotência.
4. **Proteção dos dados das cartas equivalente à dos salários**, no armazenamento e nas consultas.
5. **Bloqueio de emissão no servidor** para movimento cancelado/inativo.
6. **Tratamento de registros antigos** com pendência explícita.
7. **Renderização A4** fiel ao timbre, com formatação pt-BR e valor por extenso.
8. Testes de aceite das cartas (nenhum executado até agora).

### Pontos a investigar primeiro (bloqueiam o desenho final)

| # | Pergunta | Onde conferir | Por que importa |
| --- | --- | --- | --- |
| I1 | Quais caminhos mudam o status de uma movimentação para aprovada? (Custom API `iasp_AprovarMovimentoMerito`, edição direta no formulário, fluxos, importação, aprovação em lote, promoção por outro caminho) | Etapas registradas no Plugin Registration Tool, fluxos da solução, permissões de escrita no campo de status | Se a captura ficar só na API, outro caminho gera carta sem instantâneo |
| I2 | A captura de histórico que hoje ocorre "depois da aprovação" é assíncrona (etapa async/fluxo) ou síncrona pós-operação? | Modo e estágio de cada etapa | Etapa assíncrona pode falhar com a aprovação já confirmada |
| I3 | Como os salários são protegidos hoje: segurança de coluna, privilégio de tabela, unidade de negócio, ou apenas na interface? | Perfis de segurança de coluna, papéis de segurança | Define como proteger a nova tabela |
| I4 | Comportamento das colunas de data (vigência, aprovação): *Somente data* ou *Local do usuário*? | Definição da coluna | Causa clássica de deslocamento de um dia |
| I5 | O cancelamento muda status, desativa o registro ou ambos? Há estorno de verba vinculado? | Código das APIs e etapas | Define a regra "ativo e aprovado" |
| I6 | Onde está o cargo anterior/novo da promoção: na movimentação, no colaborador, ou em histórico próprio? | Esquema da movimentação | Promoção não pode usar o cargo atual |
| I7 | Há auditoria do Dataverse habilitada nas tabelas de movimentação e colaborador? | Configuração de auditoria | Única evidência possível para registros antigos |

## 2. Arquitetura recomendada

### Comparação

| Critério | A. Prévia e impressão no navegador (web resource) | B. Power Automate + modelo Word → PDF |
| --- | --- | --- |
| Esforço | Médio: HTML/CSS de impressão + API de emissão | Médio-alto: modelos com controles de conteúdo, fluxo, armazenamento do PDF, tratamento de erros |
| Manutenção | Texto do modelo em código/web resource; mudança de texto exige nova versão da solução | RH pode ajustar o .docx; ainda exige versionar o modelo |
| Licenciamento | Nenhum além do atual | A ação "Populate a Microsoft Word template" é classificada como premium na documentação da Microsoft; conferir licenças e conectores disponíveis no tenant antes de decidir |
| Fidelidade visual | Boa se o timbre for imagem e houver `@page` A4; depende do navegador na impressão | Alta, idêntica ao Word |
| Permissões | Execução no contexto do usuário: herda segurança do Dataverse | Fluxo roda com a conexão do dono ou de conta de serviço: risco de ler salários que o usuário não pode ver, se não houver checagem explícita |
| Falhas | Síncrono, erro imediato ao usuário | Assíncrono: tempo de espera, repetições, PDFs órfãos, monitoramento do fluxo |
| Arquivo gerado | Nenhum armazenado (o usuário imprime/salva) | PDF armazenado: exige proteção equivalente à dos salários e política de retenção |

### Recomendação: **A**, com dados e controle no servidor

Motivos: não depende de licença ou conector não confirmados; preserva o modelo de segurança do usuário; evita armazenar PDFs com salário; falhas são síncronas. A opção B pode ser reavaliada depois se o RH exigir edição autônoma do texto ou arquivamento de PDF.

Princípio central: **a interface não decide nada**. Ela exibe dados que o servidor congelou e só imprime depois que o servidor registra a emissão.

```
Aprovação (qualquer caminho)
  └─ etapa síncrona na transação ──> Instantâneo da carta (imutável)
                                         │
RH abre a prévia ──> Custom API "obter dados" (checa acesso + status) ──> prévia somente leitura
RH confirma ─────> Custom API "emitir" (rechecagem + idempotência) ──> Registro de emissão ──> impressão
```

## 3. Modelo de dados e preservação histórica (proposta)

### Tabela `Instantâneo da carta` (ex.: `iasp_cartainstantaneo`) — 1 por movimentação

| Coluna | Observação |
| --- | --- |
| Movimentação (lookup) | Chave alternativa única → impede duplicidade |
| Tipo (mérito/promoção), cenário | Copiados |
| Colaborador (lookup) + **nome completo em texto** | O texto é o que vale para a carta |
| Vigência | *Somente data* |
| Salário anterior, novo salário, percentual | Valores aprovados, nunca recalculados |
| Cargo anterior / novo (lookup + **nome em texto**) | Obrigatórios para promoção |
| Data da aprovação, aprovador, id da solicitação, versão da política | Vindos da aprovação |
| Versão do modelo (texto + timbre) | Fixada no momento da aprovação ou da 1ª emissão (decidir com RH) |
| Situação dos dados | `Completo` / `Pendente` + lista das lacunas |
| Origem | `Aprovação` / `Recuperação histórica` |
| Hash SHA-256 do conteúdo canônico | Permite detectar alteração |

Imutabilidade: etapa síncrona de pré-validação em *Update* e *Delete* rejeita alteração nas colunas financeiras e de identidade (exceto pela própria rotina de criação). Correção financeira só pelo fluxo da movimentação, que gera novo movimento e novo instantâneo.

### Tabela `Emissão da carta` (ex.: `iasp_cartaemissao`) — N por instantâneo

Instantâneo (lookup), chave de idempotência (GUID gerado ao abrir a prévia, chave alternativa), signatários (liderança, cargo, responsável de Gente e Cultura), data de emissão, emitido por, versão do modelo, hash do instantâneo usado, situação (`Emitida` / `Movimento cancelado posteriormente`).

### Modelos

Uma tabela ou variável de ambiente com as versões dos modelos e o timbre como web resource de imagem versionado. Nova versão de texto **não** altera cartas de movimentos anteriores: cada instantâneo aponta para a sua versão.

### Registros antigos

Rotina manual (no DEV, depois homologada) que cria instantâneos com origem `Recuperação histórica` **somente** a partir de evidências: campos da própria movimentação, registro de aprovação e auditoria do Dataverse (I7). Campo ausente → `Pendente`, com a lacuna nomeada. Nunca usar salário ou cargo atual. A emissão fica indisponível enquanto houver pendência.

## 4. Transacional × assíncrono

| Operação | Modo | Comportamento em falha |
| --- | --- | --- |
| Criação do instantâneo | **Síncrono, pós-operação, na mesma transação da mudança de status para aprovada** — registrado na tabela de movimentação (não só na API), para cobrir todos os caminhos de I1 | Falha desfaz a aprovação inteira; nada fica pela metade |
| Consumo da verba | Já existente; não alterar | Regressão obrigatória |
| Obter dados da prévia | Custom API síncrona, somente leitura | Erro exibido; prévia não abre |
| Emitir | Custom API síncrona: rechecar status ativo/aprovado, acesso ao salário e completude; *upsert* pela chave de idempotência | Repetição com a mesma chave devolve a emissão já gravada (sem duplicar); resposta perdida → a interface consulta pela chave antes de dizer "confirmado" |
| Recuperação de antigos | Manual, em lotes, idempotente (chave alternativa) | Pode ser reexecutada |
| Notificações, relatórios | Assíncronos, opcionais | Não afetam emissão |

Concorrência: criação protegida pela chave alternativa; alterações em emissão/cancelamento com concorrência otimista (`If-Match` com `RowVersion`), sem sobrescrita silenciosa — conflito devolve erro e a tela recarrega.

## 5. Segurança e cancelamento

- **Armazenamento:** as tabelas novas recebem os mesmos papéis que leem salários; se os salários usam segurança de coluna (I3), aplicar perfil equivalente às colunas de salário/percentual do instantâneo e das emissões. Sem privilégio de *Delete* para o RH.
- **Consultas:** a Custom API executa no contexto do usuário chamador e confere explicitamente o acesso às colunas de salário; negar acesso ao salário nega a carta. Não usar conta de serviço com privilégio ampliado.
- **Cancelamento:** "emitir" verifica o status no servidor no momento do clique; uma prévia aberta antes do cancelamento recebe recusa ao imprimir. A impressão só é liberada após resposta positiva da API.
- **Limite honesto:** impedir novas emissões é possível; **revogar um PDF já baixado ou impresso não é.** O sistema marca as emissões anteriores como `Movimento cancelado posteriormente`, e o RH decide a comunicação ao colaborador.

## 6. Interface e impressão

- Coluna **Documento** na aba Evolução salarial: `Imprimir carta` (elegível), `Pendente: <lacunas>` ou nada (não elegível/sem acesso).
- Prévia em web resource próprio (ex.: `iasp_cartamovimento.html`) para não aumentar o risco sobre `iasp_resumoorcamentario.html`, que só ganha a coluna e o link. Decisão a confirmar com quem mantém o código.
- Campos editáveis: liderança, cargo da liderança, responsável de Gente e Cultura, data de emissão. Demais campos somente leitura.
- Formatação calculada **no servidor** e devolvida pronta: datas "1 de fevereiro de 2027", competências "02/2027", valores "R$ 10.500,00" e extenso ("dez mil e quinhentos reais"). Uma única implementação evita divergência entre tela e carta.
- Impressão: `@page { size: A4; margin: … }`, timbre como imagem em resolução de impressão, `@media print` ocultando menus/botões, quebra controlada para nomes e cargos longos, fontes definidas.

## 7. Componentes que precisariam mudar no DEV (proposta)

| Componente | Mudança | Existente? |
| --- | --- | --- |
| `iasp_resumoorcamentario.html` | Coluna Documento e abertura da prévia | Sim |
| `iasp_cartamovimento.html` + CSS + imagens de timbre | Prévia e impressão | Novo |
| Tabelas `iasp_cartainstantaneo`, `iasp_cartaemissao` (+ chaves alternativas) | Persistência | Novas |
| Perfil de segurança de coluna / papéis | Proteção equivalente aos salários | Ajuste |
| Assembly MeritGovernance | Etapa de criação do instantâneo na aprovação; guarda de imutabilidade; formatação pt-BR | Ajuste (nova versão, ex. 1.0.0.195) |
| Custom APIs `obter dados da carta` e `emitir carta` | Leitura protegida e emissão idempotente | Novas |
| `iasp_AprovarMovimentoMerito` e demais caminhos (I1) | Somente se a etapa na tabela não cobrir algum caminho | A decidir após análise |
| Configuração das versões de modelo | Texto e timbre versionados | Nova |
| Rotina de recuperação de antigos | Execução manual e auditável | Nova |
| `iasp_mapasalarial.html`, `iasp_abonoespecial.html` | **Não alterar** | — |

Configuração protegida das etapas não acompanha a exportação da solução: documentar e reaplicar por ambiente.

## 8. Dependências

- Acesso de leitura ao DEV: solução exportada, código-fonte da MeritGovernance, Plugin Registration Tool, papéis e perfis de segurança.
- PDFs oficiais e, se possível, os .docx dos modelos; timbre em alta resolução.
- Decisão do RH: versão do modelo fixada na aprovação ou na emissão; quem pode emitir.
- Opção B apenas: confirmação de licença e conectores (Word Online Business, OneDrive/SharePoint) e política de armazenamento de PDF.
- Ambiente de testes separado, se existir, para validar a implantação do pacote.

## 9. Plano de implementação e reversão

1. Responder I1–I7 no DEV, com evidência (captura de tela ou exportação).
2. Criar tabelas, chaves e segurança; testar acesso negado antes de qualquer interface.
3. Etapa de instantâneo na aprovação; repetir regressão de congelamento, aprovação e consumo da verba.
4. Custom APIs de leitura e emissão; testes de idempotência e concorrência.
5. Prévia e impressão; validação A4 com RH.
6. Recuperação de antigos em dados fictícios.
7. Pacote para PROD como etapa separada: versão identificada, diff, lista exata de componentes, resultado dos testes, cópia para reversão; sem dados fictícios.

**Reversão:** guardar a versão anterior de `iasp_resumoorcamentario.html` e da assembly; reverter interface e desativar as etapas novas, sem excluir instantâneos, emissões ou auditoria. Tabelas novas permanecem (inertes) até decisão explícita. A desativação da etapa de instantâneo precisa vir acompanhada do bloqueio da emissão, para não gerar cartas sem instantâneo.

## 10. Roteiro de testes

**Executados nesta análise: nenhum.** Todos abaixo são propostos.

| # | Caso | Resultado esperado |
| --- | --- | --- |
| T1 | Mérito aprovado | Modelo de mérito, dados do instantâneo |
| T2 | Promoção aprovada | Modelo de promoção, cargo anterior e novo do momento da aprovação |
| T3 | Valores | Nome, percentual, salários e extenso iguais à aprovação (incluindo centavos, milhares, "um real", valores redondos) |
| T4 | Aumento posterior / alteração cadastral | Carta anterior inalterada; hash igual |
| T5 | Histórico incompleto | `Pendente` com lacuna nomeada; nenhum dado atual usado |
| T6 | Cancelamento antes de abrir a prévia | Opção indisponível |
| T7 | Cancelamento com prévia aberta | Emissão recusada pelo servidor |
| T8 | Usuário sem acesso a salário | Coluna, prévia, API e consulta direta às tabelas negadas |
| T9 | Falha na criação do instantâneo | Aprovação desfeita, verba intacta |
| T10 | Resposta perdida / clique repetido | Uma emissão por chave; interface confirma só após consulta |
| T11 | Dois usuários aprovando ou emitindo ao mesmo tempo | Um instantâneo; conflitos sinalizados, sem sobrescrita |
| T12 | Todos os caminhos de aprovação (I1) | Todos geram instantâneo |
| T13 | A4 | Cabeçalho, texto e duas assinaturas em uma página; nomes e cargos longos sem corte; botões ocultos |
| T14 | Datas | Vigência em 1º do mês e 31/12 sem deslocamento, em fuso de São Paulo e UTC |
| T15 | Regressão | Congelamento, aprovação, cancelamento, consumo da verba e telas de mapa salarial e abono preservados; 36 + 19 testes existentes passam |
