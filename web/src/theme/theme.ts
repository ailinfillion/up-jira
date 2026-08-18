import { createTheme } from "@mui/material/styles";

// Paleta azul/violeta, limpia y amigable. Light-first (default), con variante dark.

const accentLight = "#5B5FEF";
const accentLightDark = "#4448C7";
const accentDark = "#8B85FF";
const accentDarkDark = "#6E68E8";

export function createUpJiraTheme(fontFamily: string) {
  return createTheme({
    cssVariables: { colorSchemeSelector: "class" },
    colorSchemes: {
      light: {
        palette: {
          mode: "light",
          primary: { main: accentLight, dark: accentLightDark, contrastText: "#FFFFFF" },
          secondary: { main: "#7C6AE0" },
          background: {
            default: "#F6F6FC",
            paper: "#FFFFFF",
          },
          text: {
            primary: "#221F35",
            secondary: "#635F7A",
          },
          divider: "rgba(34, 31, 53, 0.08)",
        },
      },
      dark: {
        palette: {
          mode: "dark",
          primary: { main: accentDark, dark: accentDarkDark, contrastText: "#181733" },
          secondary: { main: "#A79BFF" },
          background: {
            default: "#15141F",
            paper: "#1C1B2C",
          },
          text: {
            primary: "#EBEAF6",
            secondary: "#A6A2C4",
          },
          divider: "rgba(235, 234, 246, 0.08)",
        },
      },
    },
    shape: { borderRadius: 14 },
    typography: {
      fontFamily,
      h1: { fontWeight: 600 },
      h2: { fontWeight: 600 },
      h6: { fontWeight: 600 },
      button: { fontWeight: 600, textTransform: "none" },
    },
    components: {
      MuiButton: {
        styleOverrides: {
          root: { borderRadius: 10, paddingInline: 18 },
        },
      },
      MuiPaper: {
        styleOverrides: {
          root: { backgroundImage: "none" },
        },
      },
      MuiAppBar: {
        styleOverrides: {
          root: {
            backgroundImage: "none",
            borderBottom: "1px solid var(--mui-palette-divider)",
          },
        },
      },
      MuiTextField: {
        defaultProps: { size: "small" },
      },
      MuiChip: {
        styleOverrides: {
          root: { fontFamily: '"JetBrains Mono", ui-monospace, monospace', fontWeight: 500 },
        },
      },
    },
  });
}
