import { defineConfig } from "vite";

// npm run build writes the app into the server's wwwroot; npm run dev serves it on :5173 and passes /api to the server
// (dotnet run in src/Studio listens on :5380).
export default defineConfig({
  build: {
    outDir: "../src/Studio/wwwroot",
    emptyOutDir: true,
    target: "es2022",
    assetsInlineLimit: 0,
  },
  server: {
    port: 5173,
    proxy: { "/api": "http://localhost:5380" },
  },
});
