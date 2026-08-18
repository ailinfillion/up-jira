import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { FontProvider } from "./context/FontContext";
import ThemedApp from "./ThemedApp";
import "./index.css";

createRoot(document.getElementById("root")!).render(
  <StrictMode>
    <FontProvider>
      <ThemedApp />
    </FontProvider>
  </StrictMode>,
);
