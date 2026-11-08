import React from "react";
import ReactDOM from "react-dom/client";
import { createBrowserRouter, Navigate } from "react-router";
import { RouterProvider } from "react-router/dom";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import "@fontsource/jetbrains-mono/400.css";
import "@fontsource/jetbrains-mono/600.css";
import "./index.css";
import Layout from "./components/Layout";
import Apis from "./pages/Apis";
import ApiDetail from "./pages/ApiDetail";
import Servers from "./pages/Servers";
import ServerDetail from "./pages/ServerDetail";
import Logs from "./pages/Logs";

const queryClient = new QueryClient({
  defaultOptions: { queries: { staleTime: 15_000, retry: 1, refetchOnWindowFocus: false } },
});

const router = createBrowserRouter([
  {
    path: "/",
    element: <Layout />,
    children: [
      { index: true, element: <Navigate to="/apis" replace /> },
      { path: "apis", element: <Apis /> },
      { path: "apis/:id", element: <ApiDetail /> },
      { path: "servers", element: <Servers /> },
      { path: "servers/:id", element: <ServerDetail /> },
      { path: "logs", element: <Logs /> },
      { path: "*", element: <Navigate to="/apis" replace /> },
    ],
  },
]);

ReactDOM.createRoot(document.getElementById("root")).render(
  <React.StrictMode>
    <QueryClientProvider client={queryClient}>
      <RouterProvider router={router} />
    </QueryClientProvider>
  </React.StrictMode>
);
