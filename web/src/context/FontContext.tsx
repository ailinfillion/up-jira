import { createContext, useContext, useMemo, useState, type ReactNode } from "react";
import { DEFAULT_FONT_LABEL, FONT_OPTIONS } from "../theme/fonts";

const STORAGE_KEY = "upjira_font";

interface FontState {
  fontLabel: string;
  fontFamily: string;
  setFontLabel: (label: string) => void;
}

const FontContext = createContext<FontState | undefined>(undefined);

function resolveFontFamily(label: string): string {
  return FONT_OPTIONS.find((f) => f.label === label)?.value
    ?? FONT_OPTIONS.find((f) => f.label === DEFAULT_FONT_LABEL)!.value;
}

export function FontProvider({ children }: { children: ReactNode }) {
  const [fontLabel, setFontLabelState] = useState<string>(
    () => localStorage.getItem(STORAGE_KEY) ?? DEFAULT_FONT_LABEL,
  );

  const setFontLabel = (label: string) => {
    setFontLabelState(label);
    localStorage.setItem(STORAGE_KEY, label);
  };

  const fontFamily = useMemo(() => resolveFontFamily(fontLabel), [fontLabel]);

  return (
    <FontContext.Provider value={{ fontLabel, fontFamily, setFontLabel }}>{children}</FontContext.Provider>
  );
}

export function useFont(): FontState {
  const ctx = useContext(FontContext);
  if (!ctx) throw new Error("useFont debe usarse dentro de FontProvider.");
  return ctx;
}
