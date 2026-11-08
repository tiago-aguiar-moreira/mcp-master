import { useState } from "react";
import { useMutation, useQueryClient } from "@tanstack/react-query";
import { FileJson, Link as LinkIcon } from "lucide-react";
import { importSpec } from "../api";
import { Card, ErrorAlert } from "./ui";

export function summaryText(s) {
  const plural = (n, one, many) => `${n} ${n === 1 ? one : many}`;
  return [
    plural(s.added, "adicionada", "adicionadas"),
    plural(s.updated, "atualizada", "atualizadas"),
    `${plural(s.removed, "removida", "removidas")} da spec`,
    plural(s.unchanged, "sem mudança", "sem mudança"),
  ].join(", ");
}

// Importa (ou reimporta) a spec: pela URL cadastrada ou colando o JSON.
export default function ImportPanel({ api, onDone, onCancel }) {
  const qc = useQueryClient();
  const [mode, setMode] = useState(api.specUrl ? "url" : "json");
  const [json, setJson] = useState("");
  const mutation = useMutation({
    mutationFn: () => importSpec(api.id, mode === "json" ? json : null),
    onSuccess: (summary) => {
      qc.invalidateQueries({ queryKey: ["apis"] });
      qc.invalidateQueries({ queryKey: ["operations", api.id] });
      onDone(summary);
    },
  });

  const tab = (value, Icon, label, disabled) => (
    <button
      type="button"
      role="tab"
      aria-selected={mode === value}
      disabled={disabled}
      onClick={() => setMode(value)}
      className={`inline-flex items-center gap-1.5 rounded-sm px-3 py-1.5 text-sm transition-colors duration-200 disabled:opacity-40 ${
        mode === value ? "bg-surface font-medium text-primary shadow-card" : "text-muted hover:text-fg"
      }`}
    >
      <Icon size={15} aria-hidden />
      {label}
    </button>
  );

  return (
    <Card title={`Importar spec de ${api.name}`} className="animate-fade-in">
      <div role="tablist" className="mb-4 inline-flex gap-1 rounded-md bg-fg/[0.06] p-1">
        {tab("url", LinkIcon, "Pela URL da spec", !api.specUrl)}
        {tab("json", FileJson, "Colar o JSON")}
      </div>
      {mode === "url" ? (
        <p className="mb-4 text-sm text-muted">
          Baixa a spec de <span className="font-mono text-fg break-all">{api.specUrl}</span>.
        </p>
      ) : (
        <div className="mb-4">
          <label className="label" htmlFor={`spec-json-${api.id}`}>
            Documento OpenAPI (JSON)
          </label>
          <textarea
            id={`spec-json-${api.id}`}
            className="input min-h-[160px] font-mono text-[0.8125rem]"
            value={json}
            onChange={(e) => setJson(e.target.value)}
            placeholder='{ "openapi": "3.0.1", "paths": { ... } }'
            spellCheck={false}
          />
        </div>
      )}
      <p className="mb-4 text-xs text-muted">Operações novas entram desativadas. Seus nomes e descrições customizados são mantidos.</p>
      <ErrorAlert error={mutation.error} />
      <div className="mt-3 flex gap-2">
        <button
          type="button"
          className="btn btn-primary"
          disabled={mutation.isPending || (mode === "json" && json.trim() === "")}
          onClick={() => mutation.mutate()}
        >
          {mutation.isPending ? "Importando..." : "Importar"}
        </button>
        <button type="button" className="btn btn-ghost" onClick={onCancel} disabled={mutation.isPending}>
          Cancelar
        </button>
      </div>
    </Card>
  );
}
