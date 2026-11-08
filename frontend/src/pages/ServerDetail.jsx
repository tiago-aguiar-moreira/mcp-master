import { useEffect, useState } from "react";
import { Link, useNavigate, useParams } from "react-router";
import { useMutation, useQueries, useQuery, useQueryClient } from "@tanstack/react-query";
import { ArrowLeft, KeyRound, Monitor, Terminal, Trash2, TriangleAlert, Wrench } from "lucide-react";
import { deleteServer, generateToken, getServer, listApis, listOperations, linkOperations, updateServer } from "../api";
import { buildConnectionSnippets } from "../lib/connectionSnippets";
import { Card, CodeBlock, CopyButton, ErrorAlert, Field, Notice, PageHeader, Skeleton, Toggle } from "../components/ui";

const TOKEN_PLACEHOLDER = "<seu-token>";

export default function ServerDetail() {
  const { id } = useParams();
  const qc = useQueryClient();
  const navigate = useNavigate();
  const server = useQuery({ queryKey: ["servers", id], queryFn: () => getServer(id) });

  const onSaved = (saved) => {
    qc.setQueryData(["servers", id], saved);
    qc.invalidateQueries({ queryKey: ["servers"], exact: true });
  };
  const toggle = useMutation({
    mutationFn: (enabled) => updateServer(id, { name: server.data.name, instructions: server.data.instructions, enabled }),
    onSuccess: onSaved,
  });
  const remove = useMutation({
    mutationFn: () => deleteServer(id),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ["servers"] });
      navigate("/servers");
    },
  });

  if (server.isPending) {
    return (
      <div className="space-y-3">
        <Skeleton className="h-8 w-48" />
        <Skeleton className="h-4 w-96 max-w-full" />
        <div className="grid gap-5 pt-4 lg:grid-cols-2">
          <Skeleton className="h-64" />
          <Skeleton className="h-64" />
        </div>
      </div>
    );
  }
  if (server.isError) return <ErrorAlert error={server.error} />;

  const s = server.data;
  const url = `${window.location.origin}/mcp/${s.slug}`;

  return (
    <div>
      <Link to="/servers" className="mb-3 inline-flex items-center gap-1 text-sm no-underline hover:underline">
        <ArrowLeft size={15} aria-hidden />
        Servidores MCP
      </Link>
      <PageHeader
        title={s.name}
        subtitle={url}
        mono
        actions={
          <label className="inline-flex items-center gap-2 text-sm">
            <span className={s.enabled ? "font-medium text-success" : "text-muted"}>{s.enabled ? "Ativo" : "Inativo"}</span>
            <Toggle checked={s.enabled} disabled={toggle.isPending} label="Servidor ativo" onChange={(v) => toggle.mutate(v)} />
          </label>
        }
      />
      {toggle.error && (
        <div className="mb-4">
          <ErrorAlert error={toggle.error} />
        </div>
      )}

      <div className="grid items-start gap-5 lg:grid-cols-2">
        <div className="space-y-5">
          <DataCard server={s} onSaved={onSaved} onDelete={() => {
            if (window.confirm(`Excluir o servidor ${s.name}? O conector deixa de funcionar no Claude.`)) remove.mutate();
          }} deleting={remove.isPending} deleteError={remove.error} />
          <ToolsCard server={s} onSaved={onSaved} />
        </div>
        <ConnectCards server={s} url={url} onTokenGenerated={() => qc.invalidateQueries({ queryKey: ["servers"] })} />
      </div>
    </div>
  );
}

function DataCard({ server, onSaved, onDelete, deleting, deleteError }) {
  const [name, setName] = useState(server.name);
  const [instructions, setInstructions] = useState(server.instructions ?? "");
  const save = useMutation({
    mutationFn: () => updateServer(server.id, { name, instructions, enabled: server.enabled }),
    onSuccess: onSaved,
  });
  const dirty = name !== server.name || instructions !== (server.instructions ?? "");

  return (
    <Card title="Dados">
      <form
        className="space-y-4"
        onSubmit={(e) => {
          e.preventDefault();
          save.mutate();
        }}
      >
        <Field label="Nome" htmlFor="srv-name">
          <input id="srv-name" className="input" value={name} onChange={(e) => setName(e.target.value)} required />
        </Field>
        <Field label="Instruções para a LLM (opcional)" htmlFor="srv-instr">
          <textarea id="srv-instr" className="input min-h-[96px]" value={instructions} onChange={(e) => setInstructions(e.target.value)} />
        </Field>
        <ErrorAlert error={save.error || deleteError} />
        <div className="flex flex-wrap items-center gap-2">
          <button type="submit" className="btn btn-primary" disabled={save.isPending || !dirty}>
            Salvar
          </button>
          {save.isSuccess && !dirty && <span className="text-sm text-success">Salvo.</span>}
          <button type="button" className="btn btn-danger ml-auto" onClick={onDelete} disabled={deleting}>
            <Trash2 size={15} aria-hidden />
            Excluir servidor
          </button>
        </div>
      </form>
    </Card>
  );
}

function ToolsCard({ server, onSaved }) {
  const apis = useQuery({ queryKey: ["apis"], queryFn: listApis });
  const opQueries = useQueries({
    queries: (apis.data ?? []).map((a) => ({ queryKey: ["operations", a.id], queryFn: () => listOperations(a.id) })),
  });
  const [selected, setSelected] = useState(() => new Set(server.operationIds));
  // Ressincroniza só quando o conjunto salvo muda de fato (não a cada nova referência do array).
  const savedKey = [...server.operationIds].sort().join(",");
  useEffect(() => setSelected(new Set(server.operationIds)), [savedKey]); // eslint-disable-line react-hooks/exhaustive-deps

  const save = useMutation({
    mutationFn: () => linkOperations(server.id, [...selected]),
    onSuccess: onSaved,
  });

  const loading = apis.isPending || opQueries.some((q) => q.isPending);
  const groups = (apis.data ?? []).map((a, i) => ({
    api: a,
    // Mostra as operações ativas e também as já vinculadas que foram desativadas (para poder desvincular).
    ops: (opQueries[i]?.data ?? []).filter((o) => o.enabled || server.operationIds.includes(o.id)),
  }));

  const original = new Set(server.operationIds);
  const dirty = selected.size !== original.size || [...selected].some((x) => !original.has(x));
  const flip = (opId) =>
    setSelected((cur) => {
      const next = new Set(cur);
      next.has(opId) ? next.delete(opId) : next.add(opId);
      return next;
    });

  return (
    <Card title="Ferramentas deste servidor">
      {loading ? (
        <div className="space-y-2">
          <Skeleton className="h-3 w-24" />
          <Skeleton className="h-5 w-2/3" />
          <Skeleton className="h-5 w-1/2" />
        </div>
      ) : apis.isError ? (
        <ErrorAlert error={apis.error} />
      ) : groups.length === 0 ? (
        <div className="flex items-start gap-2 text-sm text-muted">
          <Wrench size={16} className="mt-0.5 shrink-0" aria-hidden />
          <p>
            Nenhuma API cadastrada. <Link to="/apis">Cadastre uma API</Link> e ative as operações que devem virar ferramentas.
          </p>
        </div>
      ) : (
        <div className="space-y-4">
          {groups.map(({ api, ops }) => (
            <div key={api.id}>
              <p className="mb-1 text-xs font-semibold uppercase tracking-wide text-muted">{api.name}</p>
              {ops.length === 0 ? (
                <p className="text-sm text-muted">
                  Nenhuma operação ativa nesta API. <Link to={`/apis/${api.id}`}>Ativar operações</Link>
                </p>
              ) : (
                <ul className="space-y-0.5">
                  {ops.map((op) => (
                    <li key={op.id}>
                      <label className="flex cursor-pointer items-center gap-2.5 rounded-sm px-1 py-1 hover:bg-fg/5">
                        <input
                          type="checkbox"
                          className="h-4 w-4 accent-[rgb(var(--primary))]"
                          checked={selected.has(op.id)}
                          onChange={() => flip(op.id)}
                        />
                        <span className="font-mono text-[0.8125rem]">{op.toolName}</span>
                        {!op.enabled && <span className="tag tag-warn">desativada na API</span>}
                      </label>
                    </li>
                  ))}
                </ul>
              )}
            </div>
          ))}
          <ErrorAlert error={save.error} />
          <div className="flex items-center gap-2">
            <button type="button" className="btn btn-primary" disabled={save.isPending || !dirty} onClick={() => save.mutate()}>
              Salvar seleção
            </button>
            <span className="text-sm text-muted">
              {selected.size} {selected.size === 1 ? "ferramenta selecionada" : "ferramentas selecionadas"}
            </span>
          </div>
        </div>
      )}
    </Card>
  );
}

function ConnectCards({ server, url, onTokenGenerated }) {
  // O token só existe neste estado em memória: some ao sair da página, como avisado.
  const [token, setToken] = useState(null);
  const gen = useMutation({
    mutationFn: () => generateToken(server.id),
    onSuccess: (res) => {
      setToken(res.token);
      onTokenGenerated();
    },
  });
  const snippets = buildConnectionSnippets(window.location.origin, server.slug, token ?? TOKEN_PLACEHOLDER);

  const generate = () => {
    if (server.hasToken && !window.confirm("Gerar um novo token invalida o anterior. Continuar?")) return;
    gen.mutate();
  };

  return (
    <div className="space-y-5">
      <Card title="Token de acesso" actions={<KeyRound size={17} className="text-muted" aria-hidden />}>
        {token ? (
          <div className="space-y-3">
            <Notice tone="warn" icon={TriangleAlert}>
              Copie agora: este token não será exibido de novo. Gerar outro invalida o anterior.
            </Notice>
            <CodeBlock label="Token">{token}</CodeBlock>
            <div className="flex flex-wrap gap-2">
              <CopyButton text={token} />
              <button type="button" className="btn btn-secondary" onClick={generate} disabled={gen.isPending}>
                Gerar novo token
              </button>
            </div>
          </div>
        ) : (
          <div className="space-y-3">
            <p className="text-sm text-muted">
              {server.hasToken
                ? "Já existe um token para este servidor. Ele não pode ser exibido de novo; gere outro se precisar (o anterior deixa de funcionar)."
                : "Este servidor ainda não tem token. Gere um para conectar no Claude: ele aparece uma única vez."}
            </p>
            <button type="button" className="btn btn-primary" onClick={generate} disabled={gen.isPending}>
              <KeyRound size={15} aria-hidden />
              {server.hasToken ? "Gerar novo token" : "Gerar token"}
            </button>
          </div>
        )}
        {gen.error && (
          <div className="mt-3">
            <ErrorAlert error={gen.error} />
          </div>
        )}
      </Card>

      <Card title="URL do servidor">
        <CodeBlock label="URL do servidor">{url}</CodeBlock>
        <div className="mt-3">
          <CopyButton text={url} />
        </div>
      </Card>

      <Card title="Conectar no Claude Code" actions={<Terminal size={17} className="text-muted" aria-hidden />}>
        <CodeBlock label="Comando do Claude Code">{snippets.claudeCode}</CodeBlock>
        <SnippetFooter token={token} text={snippets.claudeCode} />
      </Card>

      <Card title="Conectar no Claude Desktop (claude_desktop_config.json)" actions={<Monitor size={17} className="text-muted" aria-hidden />}>
        <p className="mb-2 text-xs text-muted">
          Adicione a entrada dentro de <span className="font-mono">"mcpServers"</span>.
        </p>
        <CodeBlock label="Configuração do Claude Desktop">{snippets.claudeDesktop}</CodeBlock>
        <SnippetFooter token={token} text={snippets.claudeDesktop} />
      </Card>
    </div>
  );
}

function SnippetFooter({ token, text }) {
  return (
    <div className="mt-3 flex flex-wrap items-center gap-3">
      <CopyButton text={text} />
      {!token && (
        <span className="text-xs text-muted">
          Troque <span className="font-mono">{TOKEN_PLACEHOLDER}</span> pelo token, ou gere um novo para preencher aqui.
        </span>
      )}
    </div>
  );
}
