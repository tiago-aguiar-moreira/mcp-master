import { describe, it, expect } from "vitest";
import { buildConnectionSnippets } from "./connectionSnippets";

describe("buildConnectionSnippets", () => {
  const snippets = buildConnectionSnippets("https://x.io", "cutout", "mcpm_abc");

  it("monta o comando do Claude Code com transporte http e o header Bearer", () => {
    expect(snippets.claudeCode).toBe(
      'claude mcp add --transport http cutout https://x.io/mcp/cutout --header "Authorization: Bearer mcpm_abc"'
    );
  });

  it("monta a entrada do claude_desktop_config.json com mcp-remote e o token em env", () => {
    expect(snippets.claudeDesktop).toBe(
      [
        '"cutout": {',
        '  "command": "npx",',
        '  "args": [',
        '    "-y",',
        '    "mcp-remote",',
        '    "https://x.io/mcp/cutout",',
        '    "--header",',
        '    "Authorization:Bearer ${MCP_TOKEN}"',
        "  ],",
        '  "env": {',
        '    "MCP_TOKEN": "mcpm_abc"',
        "  }",
        "}",
      ].join("\n")
    );
  });
});
