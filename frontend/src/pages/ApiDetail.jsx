import { useMemo, useState } from "react";
import { Link, useLocation, useNavigate, useParams } from "react-router";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { ArrowLeft, CircleCheck, Download, Pencil, Search, TriangleAlert, Wrench } from "lucide-react";
import { deleteApi, getApi, listOperations, patchOperation, updateApi } from "../api";
import { formatWhen } from "../lib/format";
import ApiForm from "../components/ApiForm";
import ImportPanel, { summaryText } from "../components/ImportPanel";
import { EmptyState, ErrorAlert, MethodTag, Notice, PageHeader, Skeleton, TableSkeleton, Toggle } from "../components/ui";

const isBlocked = (op) => op.removedFromSpec || op.unsupportedReason != null;

const FILTERS = {
  all: { label: "Todas", test: () => true },
  enabled: { label: "Ativas", test: (op) => op.enabled },
  disabled: { label: "Inativas", test: (op) => !op.enabled && !isBlocked(op) },
  blocked: { label: "Bloqueadas", test: isBlocked },
};

export default function ApiDetail() {
  const { id } = useParams();
  const location = useLocation();
  const navigate = useNavigate();
  const qc = useQueryClient();
  const api = useQuery({ queryKey: ["apis", id], queryFn: () => getApi(id) });
  const ops = useQuery({ queryKey: ["operations", id], queryFn: () => listOperations(id) });
  const [panel, setPanel] = useState(null); // null | "edit" | "import"
  const [summary, setSummary] = useState(location.state?.importSummary ?? null);
  const [importError, setImportError] = useState(location.state?.importError ?? null);
  const [filter, setFilter] = useState("all");
  const [search, setSearch] = useState("");
  const [editingId, setEditingId] = useState(null);

  const save = useMutation({
    mutationFn: (data) => updateApi(id, data),
    onSuccess: (saved) => {
      qc.setQueryData(["apis", id], saved);
      qc.invalidateQueries({ queryKey: ["apis"] });
      setPanel(null);
    },
  });
  const remove = useMutation({
    mutationFn: () => deleteApi(id),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ["apis"] });
      navigate("/apis");
    },
  });

  const visible = useMemo(() => {
    const term = search.trim().toLowerCase();
    return (ops.data ?? []).filter(
      (op) =>
        FILTERS[filter].test(op) &&
        (!term ||
          op.toolName.toLowerCase().includes(term) ||
          op.pathTemplate.toLowerCase().includes(term) ||
          (op.toolDescription ?? "").toLowerCase().includes(term))
    );
  }, [ops.data, filter, search]);

  if (api.isPending) {
    return (
      <div className="space-y-3">
        <Skeleton className="h-8 w-48" />
        <Skeleton className="h-4 w-72" />
        <div className="pt-4">
          <TableSkeleton rows={5} cols={4} />
        </div>
      </div>
    );
  }
  if (api.isError) return <ErrorAlert error={api.error} />;

  const a = api.data;
  const total = ops.data?.length ?? a.operationCount;
  const enabled = ops.data ? ops.data.filter((o) => o.enabled).length : a.enabledCount;
  const subtitle = [
    `${total} ${total === 1 ? "operação" : "operações"}`,
    `${enabled} ${enabled === 1 ? "ativa" : "ativas"}`,
    a.lastImportedAt ? `importada ${formatWhen(a.lastImportedAt)}` : "nunca importada",
  ].join(" · ");

  return (
    <div>
      <Link to="/apis" className="mb-3 inline-flex items-center gap-1 text-sm no-underline hover:underline">
        <ArrowLeft size={15} aria-hidden />
        APIs
      </Link>
      <PageHeader
        title={a.name}
        subtitle={subtitle}
        actions={
          <>
            <button type="button" className="btn btn-secondary" onClick={() => { save.reset(); setPanel(panel === "edit" ? null : "edit"); }}>
              <Pencil size={15} aria-hidden />
              Editar API
            </button>
            <button type="button" className="btn btn-secondary" onClick={() => setPanel(panel === "import" ? null : "import")}>
              <Download size={15} aria-hidden />
              {a.lastImportedAt ? "Reimportar spec" : "Importar spec"}
            </button>
          </>
        }
      />

      {panel && (
        <div className="mb-5">
          {panel === "edit" ? (
            <ApiForm
              api={a}
              busy={save.isPending || remove.isPending}
              error={save.error || remove.error}
              onCancel={() => setPanel(null)}
              onSubmit={(data) => save.mutate(data)}
              onDelete={() => {
                if (window.confirm(`Excluir a API ${a.name}? As operações e os vínculos com servidores serão apagados.`))
                  remove.mutate();
              }}
            />
          ) : (
            <ImportPanel
              api={a}
              onCancel={() => setPanel(null)}
              onDone={(result) => {
                setPanel(null);
                setImportError(null);
                setSummary(result);
                qc.invalidateQueries({ queryKey: ["apis", id] });
              }}
            />
          )}
        </div>
      )}

      {summary && (
        <div className="mb-4">
          <Notice tone="ok" icon={CircleCheck}>
            Última importação: {summaryText(summary)}. Operações novas entram desativadas.
          </Notice>
        </div>
      )}
      {importError && (
        <div className="mb-4">
          <Notice tone="warn" icon={TriangleAlert}>
            A API foi salva, mas a importação falhou: {importError}
          </Notice>
        </div>
      )}

      {ops.isPending ? (
        <TableSkeleton rows={5} cols={4} />
      ) : ops.isError ? (
        <ErrorAlert error={ops.error} />
      ) : ops.data.length === 0 ? (
        <EmptyState
          icon={Wrench}
          title="Nenhuma operação importada"
          text="Importe a spec OpenAPI desta API para listar os endpoints que podem virar ferramentas."
          action={
            <button type="button" className="btn btn-primary" onClick={() => setPanel("import")}>
              <Download size={16} aria-hidden />
              Importar spec
            </button>
          }
        />
      ) : (
        <>
          <div className="mb-3 flex flex-wrap items-center gap-2">
            <label className="sr-only" htmlFor="op-filter">
              Filtrar operações
            </label>
            <select id="op-filter" className="input w-auto py-1.5 text-sm" value={filter} onChange={(e) => setFilter(e.target.value)}>
              {Object.entries(FILTERS).map(([key, f]) => (
                <option key={key} value={key}>
                  {f.label}
                </option>
              ))}
            </select>
            <div className="relative w-full max-w-xs">
              <Search size={15} className="pointer-events-none absolute left-2.5 top-1/2 -translate-y-1/2 text-muted" aria-hidden />
              <input
                className="input py-1.5 pl-8 text-sm"
                placeholder="Buscar operação..."
                aria-label="Buscar operação"
                value={search}
                onChange={(e) => setSearch(e.target.value)}
              />
            </div>
          </div>
          <div className="card overflow-x-auto">
            <table className="table-base">
              <thead>
                <tr>
                  <th className="w-14">Ativa</th>
                  <th className="w-[34%]">Método / caminho</th>
                  <th>Ferramenta (nome e descrição vistos pela LLM)</th>
                  <th className="w-24">Pedir autorização</th>
                </tr>
              </thead>
              <tbody>
                {visible.map((op) => (
                  <OperationRow
                    key={op.id}
                    op={op}
                    apiId={id}
                    editing={editingId === op.id}
                    onEdit={() => setEditingId(op.id)}
                    onClose={() => setEditingId(null)}
                  />
                ))}
                {visible.length === 0 && (
                  <tr>
                    <td colSpan={4} className="py-6 text-center text-muted">
                      Nenhuma operação corresponde ao filtro.
                    </td>
                  </tr>
                )}
              </tbody>
            </table>
          </div>
        </>
      )}
    </div>
  );
}

function OperationRow({ op, apiId, editing, onEdit, onClose }) {
  const qc = useQueryClient();
  const patch = useMutation({
    mutationFn: (data) => patchOperation(op.id, data),
    onSuccess: (updated) => {
      qc.setQueryData(["operations", apiId], (list) => list?.map((o) => (o.id === updated.id ? updated : o)));
      qc.invalidateQueries({ queryKey: ["apis"] });
    },
  });
  const blocked = isBlocked(op);
  // O erro aparece junto do controle que o causou.
  const approvalFailed = patch.variables?.requiresApproval !== undefined;
  const approvalError = approvalFailed ? patch.error : null;
  const otherError = approvalFailed ? null : patch.error;

  return (
    <tr className={editing ? "bg-surface-sunken" : blocked ? "opacity-80" : ""}>
      <td>
        <Toggle
          checked={op.enabled}
          disabled={(blocked && !op.enabled) || patch.isPending}
          label={`Ativar ${op.toolName}`}
          title={blocked ? "Operação bloqueada: não pode ser ativada" : undefined}
          onChange={(value) => patch.mutate({ enabled: value })}
        />
      </td>
      <td>
        <div className="flex items-start gap-2">
          <MethodTag method={op.method} />
          <span className="whitespace-nowrap font-mono text-[0.8125rem]">{op.pathTemplate}</span>
        </div>
      </td>
      <td>
        {editing ? (
          <OperationEditor op={op} onSave={(data) => patch.mutateAsync(data).then(onClose)} onCancel={() => { patch.reset(); onClose(); }} pending={patch.isPending} error={otherError} />
        ) : (
          <div className="group flex items-start justify-between gap-2">
            <div className="min-w-0">
              <div className="flex flex-wrap items-center gap-1.5">
                <span className="font-mono text-[0.8125rem] font-semibold">{op.toolName}</span>
                {op.customName && <span className="tag tag-info">nome customizado</span>}
                {op.removedFromSpec && <span className="tag tag-bad">removida da spec</span>}
                {op.unsupportedReason && <span className="tag tag-bad">não suportada: {op.unsupportedReason}</span>}
              </div>
              {op.toolDescription && <p className="mt-0.5 line-clamp-2 text-[0.8125rem] text-muted">{op.toolDescription}</p>}
              {otherError && <p className="mt-1 text-xs text-danger">{otherError.message}</p>}
            </div>
            <button type="button" className="btn btn-ghost shrink-0" onClick={onEdit} aria-label={`Editar ${op.toolName}`} title="Editar nome e descrição">
              <Pencil size={15} aria-hidden />
            </button>
          </div>
        )}
      </td>
      <td>
        <Toggle
          checked={op.requiresApproval}
          disabled={patch.isPending}
          label={`Pedir autorização para ${op.toolName}`}
          title="O cliente MCP pede confirmação antes de executar a ferramenta"
          onChange={(value) => patch.mutate({ requiresApproval: value })}
        />
        {approvalError && <p className="mt-1 text-xs text-danger">{approvalError.message}</p>}
      </td>
    </tr>
  );
}

function OperationEditor({ op, onSave, onCancel, pending, error }) {
  const [name, setName] = useState(op.toolName);
  const [description, setDescription] = useState(op.toolDescription ?? "");

  const submit = (e) => {
    e.preventDefault();
    // "" volta ao valor importado; igual ao importado também volta (sem customização redundante).
    const customName = name.trim() === "" || name.trim() === op.importedName ? "" : name.trim();
    const customDescription =
      description.trim() === "" || description.trim() === (op.importedDescription ?? "") ? "" : description;
    onSave({ customName, customDescription }).catch(() => {});
  };

  return (
    <form onSubmit={submit} className="space-y-3">
      <div>
        <label className="label" htmlFor={`op-name-${op.id}`}>
          Nome
        </label>
        <input id={`op-name-${op.id}`} className="input font-mono text-sm" value={name} onChange={(e) => setName(e.target.value)} maxLength={64} />
      </div>
      <div>
        <label className="label" htmlFor={`op-desc-${op.id}`}>
          Descrição
        </label>
        <textarea id={`op-desc-${op.id}`} className="input min-h-[72px] text-sm" value={description} onChange={(e) => setDescription(e.target.value)} />
      </div>
      <p className="text-xs text-muted">
        Original da spec: <span className="font-mono text-fg">{op.importedName}</span>
        {op.importedDescription ? <>, &ldquo;{op.importedDescription}&rdquo;</> : ", sem descrição"}
        {" · "}
        <button
          type="button"
          className="font-medium text-primary hover:underline"
          onClick={() => {
            setName(op.importedName);
            setDescription(op.importedDescription ?? "");
          }}
        >
          restaurar
        </button>
      </p>
      <ErrorAlert error={error} />
      <div className="flex gap-2">
        <button type="submit" className="btn btn-primary" disabled={pending}>
          Salvar
        </button>
        <button type="button" className="btn btn-ghost" onClick={onCancel} disabled={pending}>
          Cancelar
        </button>
      </div>
    </form>
  );
}
