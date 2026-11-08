import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";

// Em dev a API roda em http://localhost:5080; o build vai para o wwwroot da API, que serve o SPA.
export default defineConfig({
  plugins: [react()],
  server: {
    proxy: {
      // Com a barra final: sem ela "/api" também capturaria a rota do SPA "/apis".
      "/api/": "http://localhost:5080",
      "/mcp/": "http://localhost:5080",
    },
  },
  build: {
    outDir: "../backend/src/McpMaster.Api/wwwroot",
    emptyOutDir: true,
  },
  test: {
    environment: "jsdom",
    globals: true,
    setupFiles: ["./src/test-setup.js"],
  },
});
