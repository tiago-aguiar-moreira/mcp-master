# Autorização na execução de tools destrutivas: design

## Intenção

Por padrão, toda operação `DELETE` importada deve pedir autorização na execução da tool, sem
configuração manual. O uso é pelo Claude Code, sempre com uma pessoa presente, e futuramente
também pelo ChatGPT. A solução deve usar o protocolo MCP.

## Objetivos

- `DELETE` importado já vem com "Pedir autorização" ligado.
- A opção pode ser ligada ou desligada no painel, em qualquer método.

## Fora do escopo

- Confirmação feita pelo próprio servidor (elicitation).
- Bloquear a execução no MCP Master: quem exibe a confirmação é o cliente.

## Abordagens

- **A (escolhida): marcar a tool na listagem.** Pequena, stateless e atende Claude Code e ChatGPT.
  Depende do cliente respeitar a marcação.
- **B: elicitation durante a execução.** O servidor garante a confirmação, mas exige fluxo de ida e
  volta e não há suporte confirmado no ChatGPT.

## Design

**Dado.** `ApiOperation` ganha `RequiresApproval` (bool).

**Importação.** Operação nova: `true` se o método for `DELETE`, senão `false`. Reimportação mantém o
valor escolhido pelo usuário. Se o método de uma operação existente mudar para `DELETE`, passa a `true`.

**Migration.** Cria a coluna e marca `true` nas operações `DELETE` já importadas.

**MCP (`tools/list`).** Quando `RequiresApproval` é `true`, a tool sai com:

- `_meta["anthropic/requiresUserInteraction"] = true` (booleano JSON). O Claude Code (v2.1.199 ou
  superior) pede confirmação em toda chamada, mesmo em `bypassPermissions`.
- `annotations.destructiveHint = true` e `annotations.readOnlyHint = false`, usados pelo ChatGPT.

Quando é `false`, a tool sai como hoje, sem esses campos.

**API.** `OperationResponse` expõe `requiresApproval`; `PATCH /api/operations/{id}` aceita
`requiresApproval` (`null` mantém o valor atual).

**Painel.** Na tela de detalhe da API, cada operação ganha o controle "Pedir autorização".

## Testes

- Importação: `DELETE` vem ligado, outros métodos desligados; reimportação preserva a escolha.
- `PATCH` altera o valor.
- `tools/list`: `_meta` e annotations presentes só nas tools marcadas.

## Fica a critério de quem implementa

Posição e aparência do controle no painel, seguindo o padrão visual existente.
