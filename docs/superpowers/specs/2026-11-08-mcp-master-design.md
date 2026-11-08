# MCP Master: design

Data: 2026-11-08
Status: aprovado em 2026-11-08

## 1. Intenção e motivação

O Tiago tem (ou terá) sistemas próprios com APIs REST e quer que uma LLM (Claude Desktop e Claude Code hoje; futuramente um agente próprio dentro do MyTube Studio, possivelmente com outra LLM) consiga usá-los. Hoje, para isso, cada sistema precisaria de um servidor MCP próprio. O MCP Master resolve isso de forma genérica: é um gateway MCP configurável que transforma operações REST, descritas por OpenAPI, em ferramentas MCP, sem escrever código por sistema.

Ecossistema que motiva o projeto:

- **MyTube Studio** (a construir): o centro das decisões. Avalia resultados de vídeos do YouTube, sugere pautas, avalia cortes, recomenda horário e frequência de publicação.
- **Cutout** (`S:\workspace\pessoal\cutout`, quase pronto): gera cortes de vídeo de forma assíncrona.
- **Agendador de redes sociais** (open source, de terceiros): **já tem MCP próprio**. O Claude se conecta direto a ele, então fica **fora** do MCP Master.

Fluxo típico desejado: o Tiago pergunta ao Claude sobre o desempenho de um vídeo (MyTube), pede cortes novos (Cutout), consulta depois se ficaram prontos (Cutout) e manda agendar (MCP do agendador, direto).

Uso pessoal e de um único usuário. Não há pretensão de escala.

## 2. Objetivos, não-objetivos, anti-objetivos

**Objetivos**
- Expor operações de APIs REST como ferramentas MCP **sem código**, a partir de uma spec OpenAPI importada.
- Publicar **só** as operações escolhidas, com nome e descrição ajustáveis para a LLM.
- Agrupar ferramentas em **servidores MCP**, cada um com URL e token próprios.
- Registrar cada chamada de ferramenta em banco, para auditoria e depuração.
- Configurar tudo por um painel web servido pela própria API.
- Rodar no Azure com custo baixo, reaproveitando a infraestrutura do Cutout.

**Não-objetivos** (explicitamente fora do escopo agora)
- Escala horizontal, multiusuário, permissões por usuário/ferramenta.
- Resources de SQL, código (Roslyn/Jint), resposta estática ou HTTP manual sem spec. O FlipMCP tem esses recursos; aqui não são necessários.
- Transform scripts, cache de resultado, mapeamento de inputs e valores fixos.
- Logs ao vivo (SignalR), métricas e dashboards.
- Notificar a LLM de forma assíncrona (webhooks → LLM). No Claude Desktop/Code a LLM só age quando o usuário manda mensagem, então o acompanhamento é por ferramentas de consulta de status.
- Agregar/proxiar servidores MCP de terceiros, como o do agendador.
- OAuth para os clientes MCP. Só entra se o header fixo não funcionar em algum cliente.

**Anti-objetivos** (o que faria o projeto fracassar mesmo funcionando)
- Virar uma réplica do FlipMCP. A regra é manter o pé no chão: só entra o que o uso real pede.
- Reinventar o que o SDK MCP de .NET já entrega (transporte, protocolo, roteamento).
- Exigir deploy para mudar uma ferramenta. A configuração vive no banco.

## 3. Restrições

- **.NET**, publicado no **Azure**.
- **Banco de dados** para as configurações e os logs.
- **Front-end servido pela API**.
- Clientes iniciais: Claude Desktop e Claude Code via conector MCP remoto (Streamable HTTP). Não depender de nada específico do Claude, por causa do agente futuro com outra LLM.

## 4. Decisões tomadas

### 4.1 Decididas pelo Tiago
- Os servidores MCP se conectam a APIs REST; **import de OpenAPI** é o recurso mais importante.
- **Logs de chamadas persistidos em banco** para auditoria.
- **O Cutout será ajustado** para se adequar à plataforma (ver §7). O MyTube Studio já nasce no mesmo padrão.
- Agendador fora do escopo; o Claude conecta direto no MCP dele.
- Seguir o que o framework MCP oferece em vez de construir mecanismos próprios.
- Foco estrito no uso real (ver anti-objetivos).

### 4.2 Propostas por mim e aceitas pelo Tiago ("está ótimo")
- **Stack e infra iguais às do Cutout:** .NET 10 Minimal APIs, EF Core 10 + Npgsql, PostgreSQL (banco `mcpmaster` no Flexible Server compartilhado já existente, `cutout\infra\shared-database`), front React + Vite + TanStack Query + Tailwind gerado no `wwwroot` da API, Azure Container Apps, ACR, Bicep, GitHub Actions com OIDC. O Cutout serve de referência de estrutura de solução, Dockerfile, Bicep e pipelines.
- **SDK MCP oficial** `ModelContextProtocol.AspNetCore` em modo **stateless**, com `MapMcp("/mcp/{slug}")` e `HttpServerTransportOptions.ConfigureSessionOptions` montando a lista de ferramentas a partir do banco a cada requisição, conforme o exemplo oficial `AspNetCoreMcpPerSessionTools` do repositório `modelcontextprotocol/csharp-sdk`. Fixar a versão exata do pacote, sem curinga.
- **Autenticação do painel/API de gestão:** Easy Auth do Container Apps + Entra ID liberando só a identidade do dono (mesmo padrão do `cutout\infra\apps.bicep`). Nenhum código de login na aplicação.
- **Autenticação das rotas `/mcp/*`:** excluídas do Easy Auth (`excludedPaths`, como `/api/health` no Cutout) e protegidas por um **token por servidor MCP**, enviado como `Authorization: Bearer <token>`. O Claude permite configurar esse header no conector personalizado. O token é gerado pela plataforma, exibido uma única vez e guardado como hash.
  - **Como conectar:** no Claude Code, `claude mcp add --transport http <nome> https://<host>/mcp/<slug> --header "Authorization: Bearer <token>"`. No Claude Desktop, pelo conector personalizado com header, se disponível; senão, pelo `claude_desktop_config.json` (que o Tiago já usa), com o proxy `mcp-remote`: `"command": "npx", "args": ["-y", "mcp-remote", "https://<host>/mcp/<slug>", "--header", "Authorization:Bearer ${MCP_TOKEN}"], "env": {"MCP_TOKEN": "<token>"}`. Nenhum dos dois caminhos muda o servidor. O painel deve exibir esses dois trechos prontos para copiar.
- **Chamadas da plataforma para as APIs de destino:** credencial por API (API key em header configurável), guardada **criptografada** no banco.
- **Logs:** retenção de 30 dias com expurgo automático; resposta truncada; a credencial nunca é gravada.
- **Cadastro manual de endpoint sem spec:** fora no começo.

## 5. Como funciona

### 5.1 Conceitos

- **API**: um sistema de destino. Campos: nome, URL base, URL da spec OpenAPI (ou upload do JSON), credencial (nome do header + valor, criptografado), timeout.
- **Operação**: uma operação importada da spec (método + caminho), com o JSON Schema de entrada derivado dos parâmetros e do corpo. Campos: identificador estável (o `operationId`, ou `MÉTODO caminho` se não houver), nome da ferramenta, descrição para a LLM, ativa/inativa. Os valores importados ficam guardados à parte dos valores personalizados.
- **Servidor MCP**: um ponto de entrada para a LLM. Campos: slug (imutável, define a URL `/mcp/{slug}`), nome, descrição/instruções, hash do token, ativo/inativo. Agrega operações de uma ou mais APIs (muitos-para-muitos).
- **Log de chamada**: um registro por `tools/call`.

### 5.2 Jornada no painel

1. **Cadastrar API**: informar URL base, spec e credencial. A plataforma importa a spec e lista as operações, **todas inativas**.
2. **Revisar operações**: ativar as desejadas e ajustar nome e descrição. Os nomes de ferramenta devem seguir as regras do MCP (letras, dígitos, `_`, `-`), e o painel valida isso. O padrão sugerido é derivar o nome do `operationId` e a descrição do `summary`/`description` da spec.
3. **Reimportar**: atualiza as operações a partir da spec. Casa pelo identificador estável e **preserva** nome, descrição e ativação personalizados. Operações novas entram inativas. As que sumiram da spec são marcadas como "removidas da spec", desativadas e mostradas ao usuário, sem apagar.
4. **Criar servidor MCP**: definir slug e nome, escolher as operações e gerar o token. O painel mostra a URL completa e o token uma vez, com instruções de como cadastrar no Claude. Deve permitir **regenerar** o token.
5. **Testar** (opcional, decisão do builder): executar uma ferramenta pelo painel com argumentos em JSON, passando pelo mesmo caminho de execução e de log.
6. **Ver logs**: lista paginada das chamadas recentes com filtro por servidor, ferramenta e "só erros", e um detalhe de cada chamada.

**Visual do painel (decidido pelo Tiago):** estilo "Fluent AI", especificado em `docs/design/DESIGN.md` (fonte: https://designmd.app.br/library/estilo-fluent-ai). O layout das telas segue o mockup aprovado em 2026-11-08.

### 5.3 Fluxo de uma chamada MCP

1. O cliente faz `POST /mcp/{slug}` com `Authorization: Bearer <token>`.
2. A plataforma valida o slug (servidor existente e ativo) e o token (hash). Se falhar, responde 401/404 sem detalhes.
3. `tools/list` devolve as operações ativas vinculadas ao servidor, com nome, descrição e `inputSchema`.
4. `tools/call` localiza a operação e monta a requisição HTTP para a API de destino. Cada argumento vai para o lugar definido na spec: path, query, header ou corpo JSON. A credencial da API é injetada. A requisição respeita o timeout da API.
5. A resposta volta como conteúdo de texto (JSON quando a API devolver JSON). Respostas HTTP de erro (4xx/5xx), timeout e falha de rede voltam como resultado de ferramenta com `isError: true` e uma mensagem útil para a LLM (status + corpo truncado). Não são exceções de protocolo, para a LLM poder se corrigir.
6. Respostas **binárias** (ex.: o download de MP4 do Cutout) não são repassadas. A ferramenta devolve uma mensagem informando o tipo de conteúdo e o tamanho. Operações binárias são candidatas óbvias a ficar desativadas.
7. A resposta repassada à LLM tem um limite de tamanho; acima dele é truncada com aviso.
8. Grava o log da chamada.

### 5.4 Log de chamada

Campos: data/hora, servidor, ferramenta, argumentos recebidos, método + URL final chamada (sem a credencial), status HTTP, duração, resposta ou erro (truncados), indicador de sucesso/erro. Um job em background apaga registros com mais de 30 dias. A gravação do log não pode derrubar a chamada: se falhar, a falha só é registrada no log da aplicação.

### 5.5 Dados

Banco PostgreSQL próprio (`mcpmaster`), com migrations EF Core e convenções no padrão do Cutout. Tabelas: APIs, operações, servidores MCP, vínculo servidor↔operação, logs de chamadas. A criptografia da credencial usa uma chave vinda de segredo do Container Apps / Key Vault (ou ASP.NET Data Protection com chaves persistidas; escolha do builder).

## 6. Arquitetura

Um único Container App (`mcpmaster-api`) contendo:
- **API de gestão** (`/api/*`), consumida pelo painel.
- **Painel** (React no `wwwroot`).
- **Endpoint MCP** (`/mcp/{slug}`), via SDK oficial.
- **Job de expurgo de logs** (hosted service).

**Infraestrutura própria** *(decisão minha)*: resource group, ambiente do Container Apps, ACR, Log Analytics, Bicep e pipeline próprios do MCP Master, e um App Registration do Entra próprio para o Easy Auth. Do Cutout, só o PostgreSQL Flexible Server compartilhado é reaproveitado (banco `mcpmaster`). Assim os deploys dos dois projetos ficam independentes e o Bicep do Cutout não precisa mudar por causa do MCP Master.

**Deploy automatizado** *(pedido do Tiago)*: o GitHub Actions faz o deploy inteiro a cada push na `main` — aplica o Bicep (idempotente), publica a imagem e troca a revisão, conferindo `/api/health`. Rollback é um `workflow_dispatch` com a tag de uma imagem anterior. Na máquina do Tiago roda só um bootstrap, uma vez, para o que exige administrador (resource group, App Registrations, identidade OIDC com Contributor só no resource group do MCP Master, secrets do GitHub). O repositório é público (`tiago-aguiar-moreira/mcp-master`), com ruleset na `main` que exige PR de terceiros; o dono faz bypass.

Health check em `/api/health`. Como é um único app, não há worker, fila, Redis nem cache distribuído. A configuração é lida do banco a cada requisição MCP; com o volume de uso pessoal, isso basta. Escala mínima pode ser 0 (com cold start na primeira chamada) ou 1; escolha do builder, considerando custo.

## 7. Ajustes no Cutout (fazem parte deste trabalho)

1. **API key**: o Cutout passa a aceitar uma API key em header para clientes máquina-a-máquina. O Easy Auth precisa deixar passar as requisições com a key (ex.: excluir `/api/*` do Easy Auth e exigir, na aplicação, sessão Easy Auth **ou** API key). O builder escolhe o mecanismo, desde que o painel do Cutout continue protegido pelo login Entra do dono.
2. **`POST /api/shorts` devolve os IDs** dos cortes criados (hoje responde 202 sem corpo).
3. **`GET /api/shorts/{id}`** retorna status, erro e metadados de um corte.
4. **Spec OpenAPI acessível à plataforma**: a rota `/openapi/v1.json` (que fica fora de `/api/*`) também precisa aceitar a API key, para a reimportação por URL funcionar. Upload manual do JSON continua como alternativa. *(Decisão minha.)*
5. Revisar `summary`/`description`/`operationId` dos endpoints que serão expostos, para a spec OpenAPI chegar com boas descrições para a LLM.

**Ferramentas do Cutout a expor inicialmente:** gerar cortes, consultar status de um corte, listar cortes (incluindo **os cortes de um vídeo/episódio específico**, via o filtro `epNum` que o `GET /api/shorts` já tem; confirmar que a resposta traz o necessário para a LLM identificar cada corte: ID, título/headline, trecho e status), listar episódios e listar templates. **A transcrição não é exposta**: os tempos dos trechos virão do MyTube Studio, que terá a transcrição, ou do Tiago no chat. Com isso, as respostas são pequenas e o limite de truncamento pode ser modesto.

**Fora deste trabalho:** a detecção automática de trechos por LLM dentro do Cutout, que o Tiago quer como solução provisória enquanto o MyTube não existe, é um **projeto separado do Cutout**, com design próprio.

Esses ajustes ficam como modelo para o MyTube Studio: OpenAPI, API key, operações assíncronas que devolvem ID e consulta de status por ID.

## 8. Evoluções conhecidas (fora do escopo agora)

- Agente próprio no MyTube Studio, capaz de receber webhooks (ex.: "corte pronto") e continuar o fluxo sozinho.
- OAuth (RFC 9728 + DCR) para clientes MCP que não aceitam header fixo.
- Agregar MCPs de terceiros num único conector.
- Detecção automática de trechos por LLM no Cutout (projeto separado do Cutout).
- Cadastro manual de endpoints sem spec.

## 9. Deixado para o builder

- Estrutura de projetos da solução (seguindo o Cutout como referência).
- Design visual do painel.
- Conversão de OpenAPI em JSON Schema (ex.: `Microsoft.OpenApi` para ler a spec, resolução de `$ref`), incluindo como tratar corpos `multipart` (fora do suporte inicial; marcar a operação como não suportada).
- Valores exatos de timeout padrão, limite de truncamento e tamanho de página.
- Se haverá a tela de teste de ferramenta.
- Mecanismo de criptografia da credencial.
- Estratégia de testes (xUnit, no padrão do Cutout), com prioridade para importação/reimportação, montagem da requisição HTTP e autenticação do `/mcp`.
