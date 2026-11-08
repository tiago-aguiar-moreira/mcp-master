import { useEffect, useRef, useState } from "react";
import { Check, Copy } from "lucide-react";

export function PageHeader({ title, subtitle, actions, mono }) {
  return (
    <div className="mb-5 flex flex-wrap items-start justify-between gap-3">
      <div className="min-w-0">
        <h1 className="text-2xl font-bold leading-tight tracking-tight">{title}</h1>
        {subtitle && (
          <p className={`mt-1 text-sm text-muted ${mono ? "font-mono break-all" : ""}`}>{subtitle}</p>
        )}
      </div>
      {actions && <div className="flex flex-wrap items-center gap-2">{actions}</div>}
    </div>
  );
}

export function Card({ title, children, className = "", actions }) {
  return (
    <section className={`card p-4 sm:p-5 ${className}`}>
      {(title || actions) && (
        <div className="mb-3 flex items-center justify-between gap-2">
          {title && <h2 className="text-[0.9375rem] font-semibold">{title}</h2>}
          {actions}
        </div>
      )}
      {children}
    </section>
  );
}

export function Field({ label, htmlFor, hint, error, children, className = "" }) {
  return (
    <div className={className}>
      <label className="label" htmlFor={htmlFor}>
        {label}
      </label>
      {children}
      {hint && !error && <p className="mt-1 text-xs text-muted">{hint}</p>}
      {error && <p className="mt-1 text-xs text-danger">{error}</p>}
    </div>
  );
}

export function ErrorAlert({ error }) {
  if (!error) return null;
  return (
    <div role="alert" className="rounded-sm border border-danger/30 bg-danger-soft px-3 py-2 text-sm text-danger">
      {error.message ?? String(error)}
    </div>
  );
}

export function Notice({ children, tone = "warn", icon: Icon }) {
  const tones = {
    warn: "border-warning/30 bg-warning-soft text-warning",
    info: "border-primary/25 bg-primary-soft text-primary",
    ok: "border-success/30 bg-success-soft text-success",
  };
  return (
    <div className={`flex items-start gap-2 rounded-sm border px-3 py-2 text-sm ${tones[tone]}`}>
      {Icon && <Icon size={16} className="mt-0.5 shrink-0" aria-hidden />}
      <div>{children}</div>
    </div>
  );
}

export function Toggle({ checked, onChange, disabled, label, title }) {
  return (
    <button
      type="button"
      role="switch"
      aria-checked={checked}
      aria-label={label}
      title={title}
      disabled={disabled}
      onClick={() => onChange(!checked)}
      className={`relative inline-flex h-5 w-9 shrink-0 items-center rounded-full transition-colors duration-200 ease-out disabled:cursor-not-allowed disabled:opacity-40 ${
        checked ? "bg-primary" : "bg-line-strong"
      }`}
    >
      <span
        className={`inline-block h-3.5 w-3.5 rounded-full bg-white shadow transition-transform duration-200 ease-out ${
          checked ? "translate-x-[1.125rem]" : "translate-x-[0.1875rem]"
        }`}
      />
    </button>
  );
}

const METHOD_TONE = {
  GET: "tag-ok",
  POST: "tag-info",
  PUT: "tag-warn",
  PATCH: "tag-warn",
  DELETE: "tag-bad",
};

export function MethodTag({ method }) {
  const m = method.toUpperCase();
  return <span className={`tag ${METHOD_TONE[m] ?? "tag-neutral"} font-mono w-[4.25rem] justify-center`}>{m}</span>;
}

export function Skeleton({ className = "h-4 w-full" }) {
  return <div className={`skeleton ${className}`} aria-hidden />;
}

export function TableSkeleton({ rows = 3, cols = 4 }) {
  return (
    <div className="card overflow-hidden" aria-busy="true" aria-label="Carregando">
      <div className="border-b border-line bg-surface-sunken px-3 py-2.5">
        <Skeleton className="h-3 w-1/3" />
      </div>
      {Array.from({ length: rows }, (_, r) => (
        <div key={r} className="flex gap-4 border-b border-line px-3 py-3 last:border-b-0">
          {Array.from({ length: cols }, (_, c) => (
            <Skeleton key={c} className={`h-4 ${c === 0 ? "w-1/4" : "flex-1"}`} />
          ))}
        </div>
      ))}
    </div>
  );
}

export function EmptyState({ icon: Icon, title, text, action }) {
  return (
    <div className="card flex flex-col items-center px-6 py-10 text-center">
      <div className="mb-3 flex h-11 w-11 items-center justify-center rounded-md bg-primary-soft text-primary">
        <Icon size={22} aria-hidden />
      </div>
      <p className="font-semibold">{title}</p>
      {text && <p className="mt-1 max-w-md text-sm text-muted">{text}</p>}
      {action && <div className="mt-4">{action}</div>}
    </div>
  );
}

export function CopyButton({ text, label = "Copiar" }) {
  const [copied, setCopied] = useState(false);
  const timer = useRef();
  useEffect(() => () => clearTimeout(timer.current), []);
  const copy = async () => {
    try {
      await navigator.clipboard.writeText(text);
      setCopied(true);
      clearTimeout(timer.current);
      timer.current = setTimeout(() => setCopied(false), 1800);
    } catch {
      setCopied(false);
    }
  };
  return (
    <button type="button" className="btn btn-secondary" onClick={copy}>
      {copied ? <Check size={15} aria-hidden /> : <Copy size={15} aria-hidden />}
      {copied ? "Copiado" : label}
    </button>
  );
}

export function CodeBlock({ children, label }) {
  return (
    <pre className="code-block max-h-96 overflow-auto" aria-label={label}>
      {children}
    </pre>
  );
}
