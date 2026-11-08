import { useCallback, useState } from "react";

const KEY = "mcpm-theme";

const current = () => (document.documentElement.classList.contains("dark") ? "dark" : "light");

// Tema claro/escuro. O index.html aplica o tema inicial antes do paint; aqui só alternamos e lembramos.
export function useTheme() {
  const [theme, setTheme] = useState(current);
  const toggle = useCallback(() => {
    const next = current() === "dark" ? "light" : "dark";
    document.documentElement.classList.toggle("dark", next === "dark");
    try {
      localStorage.setItem(KEY, next);
    } catch {
      // Armazenamento bloqueado: o tema vale só nesta aba.
    }
    setTheme(next);
  }, []);
  return { theme, toggle };
}
