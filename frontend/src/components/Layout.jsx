import { NavLink, Outlet } from "react-router";
import { Moon, Plug, ScrollText, Server, Sun } from "lucide-react";
import { useTheme } from "../lib/theme";

const NAV = [
  { to: "/apis", label: "APIs", icon: Plug },
  { to: "/servers", label: "Servidores MCP", icon: Server },
  { to: "/logs", label: "Logs", icon: ScrollText },
];

export default function Layout() {
  const { theme, toggle } = useTheme();
  return (
    <div className="min-h-[100dvh] md:grid md:grid-cols-[232px_minmax(0,1fr)]">
      <div className="sticky top-0 z-[100] border-b border-line bg-surface md:static md:border-b-0 md:border-r">
        <aside className="flex items-center gap-2 px-3 py-2 md:sticky md:top-0 md:h-[100dvh] md:flex-col md:items-stretch md:px-3 md:py-5">
          <div className="mr-2 flex items-center gap-2 px-2 md:mb-6 md:mr-0">
            <span className="flex h-7 w-7 items-center justify-center rounded-md bg-primary font-mono text-[0.8125rem] font-bold text-primary-fg">
              M
            </span>
            <span className="hidden text-[0.9375rem] font-bold sm:inline">MCP Master</span>
          </div>
          <nav className="flex flex-1 gap-1 overflow-x-auto md:flex-col md:overflow-visible" aria-label="Principal">
            {NAV.map(({ to, label, icon: Icon }) => (
              <NavLink
                key={to}
                to={to}
                className={({ isActive }) =>
                  `relative flex items-center gap-2.5 whitespace-nowrap rounded-sm px-3 py-2 text-sm no-underline transition-colors duration-200 ease-out ${
                    isActive ? "bg-primary-soft font-medium text-primary" : "text-muted hover:bg-fg/5 hover:text-fg"
                  }`
                }
              >
                {({ isActive }) => (
                  <>
                    <span
                      aria-hidden
                      className={`absolute bottom-0 left-2 right-2 h-[3px] rounded-full bg-primary transition-opacity duration-200 md:bottom-2 md:left-0 md:right-auto md:top-2 md:h-auto md:w-[3px] ${
                        isActive ? "opacity-100" : "opacity-0"
                      }`}
                    />
                    <Icon size={17} aria-hidden />
                    {label}
                  </>
                )}
              </NavLink>
            ))}
          </nav>
          <button
            type="button"
            onClick={toggle}
            className="btn btn-ghost md:justify-start"
            aria-label={theme === "dark" ? "Usar tema claro" : "Usar tema escuro"}
            title={theme === "dark" ? "Usar tema claro" : "Usar tema escuro"}
          >
            {theme === "dark" ? <Sun size={17} aria-hidden /> : <Moon size={17} aria-hidden />}
            <span className="hidden md:inline">{theme === "dark" ? "Tema claro" : "Tema escuro"}</span>
          </button>
        </aside>
      </div>
      <main className="mx-auto w-full max-w-[1280px] px-4 py-6 sm:px-6 md:py-8">
        <Outlet />
      </main>
    </div>
  );
}
