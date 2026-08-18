import { useMemo } from "react";
import { CssBaseline, ThemeProvider } from "@mui/material";
import { BrowserRouter } from "react-router-dom";
import App from "./App.tsx";
import { AuthProvider } from "./context/AuthContext";
import { useFont } from "./context/FontContext";
import { ScrollTargetProvider } from "./context/ScrollTargetContext";
import { createUpJiraTheme } from "./theme/theme";

export default function ThemedApp() {
  const { fontFamily } = useFont();
  const theme = useMemo(() => createUpJiraTheme(fontFamily), [fontFamily]);

  return (
    <ThemeProvider theme={theme} defaultMode="light">
      <CssBaseline />
      <BrowserRouter>
        <AuthProvider>
          <ScrollTargetProvider>
            <App />
          </ScrollTargetProvider>
        </AuthProvider>
      </BrowserRouter>
    </ThemeProvider>
  );
}
