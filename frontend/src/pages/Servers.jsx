import { useState } from "react";
import { Link, useNavigate } from "react-router";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Plus, Server } from "lucide-react";
import { createServer, listServers } from "../api";
import { Card, EmptyState, ErrorAlert, Field, PageHeader, TableSkeleton } from "../components/ui";

export default function Servers() {
  const servers = useQuery({ queryKey: ["servers"], queryFn: listServers });
  const [creating, setCreating] = useState(false);
  const list = servers.data ?? [];

  const newButton = (
    <button type="button" className="btn btn-primary" onClick={() => setCreating(true)}>
      <Plus size={16} aria-hidden />
      Novo servidor
    </button>
  );

  return (
    <div>
      <PageHeader title="Servidores MCP" subtitle="Cada servidor é um conector no Claude." actions={newButton} />

      {creating && <NewServerForm onCancel={() => setCreating(false)} />}

      {servers.isPending ? (
        <TableSkeleton rows={2} cols={5} />
      ) : servers.isError ? (
        <ErrorAlert error={servers.error} />
      ) : list.length === 0 ? (
        !creating && (
          <EmptyState
            icon={Server}
            title="Nenhum servidor MCP"
            text="Crie um servidor, escolha as ferramentas que ele expõe e gere o token para conectar no Claude."
            action={newButton}
          />
        )
      ) : (
        <div className="card overflow-x-auto">
          <table className="table-base [&_td]:align-middle">
            <thead>
              <tr>
                <th>Nome</th>
                <th>URL</th>
                <th>Ferramentas</th>
                <th>Token</th>
                <th>Status</th>
              </tr>
            </thead>
            <tbody>
              {list.map((s) => (
                <tr key={s.id} className="transition-colors duration-200 hover:bg-primary-soft/40">
                  <td>
                    <Link to={`/servers/${s.id}`} className="font-semibold text-fg no-underline hover:text-primary">
                      {s.name}
                    </Link>
                  </td>
                  <td className="font-mono text-[0.8125rem]">/mcp/{s.slug}</td>
                  <td>{s.toolCount}</td>
                  <td>{s.hasToken ? <span className="tag tag-ok">gerado</span> : <span className="tag tag-warn">não gerado</span>}</td>
                  <td>{s.enabled ? <span className="tag tag-ok">ativo</span> : <span className="tag tag-neutral">inativo</span>}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}

function NewServerForm({ onCancel }) {
  const qc = useQueryClient();
  const navigate = useNavigate();
  const [form, setForm] = useState({ slug: "", name: "", instructions: "" });
  const set = (key) => (e) => setForm((f) => ({ ...f, [key]: e.target.value }));
  const create = useMutation({
    mutationFn: () => createServer(form),
    onSuccess: (server) => {
      qc.invalidateQueries({ queryKey: ["servers"] });
      navigate(`/servers/${server.id}`);
    },
  });

  return (
    <Card title="Novo servidor" className="mb-5 animate-fade-in">
      <form
        className="space-y-4"
        onSubmit={(e) => {
          e.preventDefault();
          create.mutate();
        }}
      >
        <div className="grid gap-4 md:grid-cols-2">
          <Field label="Slug" htmlFor="srv-slug" hint={`Vira a URL: /mcp/${form.slug || "slug"}. Letras minúsculas, números e '-'.`}>
            <input
              id="srv-slug"
              className="input font-mono text-sm"
              value={form.slug}
              onChange={(e) => setForm((f) => ({ ...f, slug: e.target.value.toLowerCase() }))}
              pattern="[a-z0-9][a-z0-9\-]{1,47}"
              placeholder="cutout"
              required
            />
          </Field>
          <Field label="Nome" htmlFor="srv-name">
            <input id="srv-name" className="input" value={form.name} onChange={set("name")} placeholder="Cutout" required />
          </Field>
        </div>
        <Field label="Instruções para a LLM (opcional)" htmlFor="srv-instr" hint="Enviadas ao Claude ao conectar: contexto e regras de uso das ferramentas.">
          <textarea id="srv-instr" className="input min-h-[88px]" value={form.instructions} onChange={set("instructions")} />
        </Field>
        <ErrorAlert error={create.error} />
        <div className="flex gap-2">
          <button type="submit" className="btn btn-primary" disabled={create.isPending}>
            Criar servidor
          </button>
          <button type="button" className="btn btn-ghost" onClick={onCancel} disabled={create.isPending}>
            Cancelar
          </button>
        </div>
      </form>
    </Card>
  );
}
