import { createContext, useContext, useState, type ReactNode } from "react";

interface ScrollTargetState {
  scrollElement: HTMLElement | null;
  setScrollElement: (el: HTMLElement | null) => void;
}

const ScrollTargetContext = createContext<ScrollTargetState | undefined>(undefined);

export function ScrollTargetProvider({ children }: { children: ReactNode }) {
  const [scrollElement, setScrollElement] = useState<HTMLElement | null>(null);
  return (
    <ScrollTargetContext.Provider value={{ scrollElement, setScrollElement }}>
      {children}
    </ScrollTargetContext.Provider>
  );
}

export function useScrollTarget(): ScrollTargetState {
  const ctx = useContext(ScrollTargetContext);
  if (!ctx) throw new Error("useScrollTarget debe usarse dentro de ScrollTargetProvider.");
  return ctx;
}
