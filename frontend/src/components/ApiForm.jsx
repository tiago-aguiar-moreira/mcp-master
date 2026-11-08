import { useState } from "react";
import { Trash2 } from "lucide-react";
import { Card, ErrorAlert, Field } from "./ui";

const EMPTY = { name: "", baseUrl: "", specUrl: "", timeoutSeconds: 30, credentialHeaderName: "", credentialValue: "" };

// Cadastro/edição de API. O valor da credencial é write-only: nunca vem da API e o campo começa vazio.
// No envio: credentialValue null = mantém a atual, "" = remove, texto = substitui.
export default function ApiForm({ api, onSubmit, onCancel, onDelete, busy, error }) {
  const editing = Boolean(api);
  const [form, setForm] = useState(() =>
    api
      ? {
          name: api.name,
          baseUrl: api.baseUrl,
          specUrl: api.specUrl ?? "",
          timeoutSeconds: api.timeoutSeconds,
          credentialHeaderName: api.credentialHeaderName ?? "",
          credentialValue: "",
        }
      : EMPTY
  );
  const [removeCredential, setRemoveCredential] = useState(false);
  const set = (key) => (e) => setForm((f) => ({ ...f, [key]: e.target.value }));

  const submit = (importAfter) => (e) => {
    e.preventDefault();
    const credentialValue = removeCredential ? "" : form.credentialValue === "" ? null : form.credentialValue;
    onSubmit(
      {
        name: form.name,
        baseUrl: form.baseUrl,
        specUrl: form.specUrl,
        timeoutSeconds: Number(form.timeoutSeconds) || 30,
        credentialHeaderName: form.credentialHeaderName,
        credentialValue,
      },
      { importAfter }
    );
  };

  const prefix = editing ? `api-${api.id}` : "api-new";
  const canImport = form.specUrl.trim() !== "";

  return (
    <Card title={editing ? `Editar ${api.name}` : "Nova API"} className="animate-fade-in">
      <form onSubmit={submit(!editing && canImport)} className="space-y-4" autoComplete="off">
        <div className="grid gap-4 md:grid-cols-2">
          <Field label="Nome" htmlFor={`${prefix}-name`}>
            <input id={`${prefix}-name`} className="input" value={form.name} onChange={set("name")} required />
          </Field>
          <Field label="URL base" htmlFor={`${prefix}-base`}>
            <input
              id={`${prefix}-base`}
              className="input font-mono"
              value={form.baseUrl}
              onChange={set("baseUrl")}
              placeholder="https://minha-api.exemplo.com"
              required
            />
          </Field>
          <Field label="URL da spec OpenAPI" htmlFor={`${prefix}-spec`} hint="Opcional: sem ela, importe colando o JSON.">
            <input
              id={`${prefix}-spec`}
              className="input font-mono"
              value={form.specUrl}
              onChange={set("specUrl")}
              placeholder="https://minha-api.exemplo.com/openapi/v1.json"
            />
          </Field>
          <Field label="Timeout (s)" htmlFor={`${prefix}-timeout`}>
            <input
              id={`${prefix}-timeout`}
              className="input"
              type="number"
              min={1}
              max={300}
              value={form.timeoutSeconds}
              onChange={set("timeoutSeconds")}
            />
          </Field>
          <Field label="Header da credencial" htmlFor={`${prefix}-header`} hint="Ex.: X-Api-Key ou Authorization.">
            <input
              id={`${prefix}-header`}
              className="input font-mono"
              value={form.credentialHeaderName}
              onChange={set("credentialHeaderName")}
              placeholder="X-Api-Key"
            />
          </Field>
          <Field
            label="Valor da credencial (não é exibido depois)"
            htmlFor={`${prefix}-secret`}
            hint={
              editing && api.hasCredential
                ? removeCredential
                  ? "A credencial será removida ao salvar."
                  : "Há uma credencial configurada. Deixe em branco para manter."
                : undefined
            }
          >
            <input
              id={`${prefix}-secret`}
              className="input font-mono"
              type="password"
              autoComplete="new-password"
              value={form.credentialValue}
              onChange={set("credentialValue")}
              disabled={removeCredential}
              placeholder={editing && api.hasCredential ? "••••••••  (configurada)" : ""}
            />
            {editing && api.hasCredential && (
              <label className="mt-2 inline-flex cursor-pointer items-center gap-2 text-sm text-muted">
                <input
                  type="checkbox"
                  className="h-4 w-4 accent-[rgb(var(--danger))]"
                  checked={removeCredential}
                  onChange={(e) => {
                    setRemoveCredential(e.target.checked);
                    setForm((f) => ({ ...f, credentialValue: "" }));
                  }}
                />
                Remover credencial
              </label>
            )}
          </Field>
        </div>

        <ErrorAlert error={error} />

        <div className="flex flex-wrap items-center gap-2">
          {editing ? (
            <button type="submit" className="btn btn-primary" disabled={busy}>
              Salvar
            </button>
          ) : (
            <>
              <button type="submit" className="btn btn-primary" disabled={busy}>
                {canImport ? "Salvar e importar spec" : "Salvar"}
              </button>
              {canImport && (
                <button type="button" className="btn btn-secondary" disabled={busy} onClick={submit(false)}>
                  Só salvar
                </button>
              )}
            </>
          )}
          <button type="button" className="btn btn-ghost" onClick={onCancel} disabled={busy}>
            Cancelar
          </button>
          {editing && onDelete && (
            <button type="button" className="btn btn-danger ml-auto" onClick={onDelete} disabled={busy}>
              <Trash2 size={15} aria-hidden />
              Excluir API
            </button>
          )}
        </div>
      </form>
    </Card>
  );
}
