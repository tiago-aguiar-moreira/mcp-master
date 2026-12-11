import { cleanup, fireEvent, render, screen, within } from "@testing-library/react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { MemoryRouter, Route, Routes } from "react-router";
import { afterEach, expect, test, vi } from "vitest";
import ApiDetail from "./ApiDetail";

vi.mock("../api", () => ({
  getApi: async () => ({ id: "1", name: "A", operationCount: 1, enabledCount: 0, lastImportedAt: null }),
  listOperations: async () => [
    { id: "op1", method: "DELETE", pathTemplate: "/items", toolName: "deleteItems", enabled: false, requiresApproval: true },
  ],
  patchOperation: async () => {
    throw new Error("Falha ao salvar");
  },
  deleteApi: vi.fn(),
  updateApi: vi.fn(),
}));

afterEach(cleanup);

test("erro ao mudar a autorização aparece na célula do próprio controle", async () => {
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MemoryRouter initialEntries={["/apis/1"]}>
        <Routes>
          <Route path="/apis/:id" element={<ApiDetail />} />
        </Routes>
      </MemoryRouter>
    </QueryClientProvider>
  );
  const toggle = await screen.findByRole("switch", { name: "Pedir autorização para deleteItems" });

  fireEvent.click(toggle);

  await screen.findByText("Falha ao salvar");
  expect(within(toggle.closest("td")).queryByText("Falha ao salvar")).not.toBeNull();
  expect(screen.getAllByText("Falha ao salvar")).toHaveLength(1);
});
