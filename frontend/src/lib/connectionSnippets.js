// Snippets prontos para colar ao conectar um servidor MCP do MCP Master no Claude.
export function buildConnectionSnippets(origin, slug, token) {
  const url = `${origin}/mcp/${slug}`;
  const claudeCode = `claude mcp add --transport http ${slug} ${url} --header "Authorization: Bearer ${token}"`;
  // Entrada de mcpServers do claude_desktop_config.json; o token fica em env e o mcp-remote expande ${MCP_TOKEN}.
  const entry = {
    command: "npx",
    args: ["-y", "mcp-remote", url, "--header", "Authorization:Bearer ${MCP_TOKEN}"],
    env: { MCP_TOKEN: token },
  };
  const claudeDesktop = `${JSON.stringify(slug)}: ${JSON.stringify(entry, null, 2)}`;
  return { claudeCode, claudeDesktop };
}
