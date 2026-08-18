export interface FontOption {
  label: string;
  value: string;
  googleFamily?: string;
}

// Las 10 tipografías más usadas en UI web. "Inter" es la que ya veníamos usando (default).
export const FONT_OPTIONS: FontOption[] = [
  { label: "Inter", value: '"Inter", "Segoe UI", system-ui, sans-serif', googleFamily: "Inter:wght@400;500;600;700" },
  { label: "Roboto", value: '"Roboto", "Segoe UI", system-ui, sans-serif', googleFamily: "Roboto:wght@400;500;700" },
  { label: "Open Sans", value: '"Open Sans", "Segoe UI", system-ui, sans-serif', googleFamily: "Open+Sans:wght@400;500;600;700" },
  { label: "Lato", value: '"Lato", "Segoe UI", system-ui, sans-serif', googleFamily: "Lato:wght@400;700" },
  { label: "Montserrat", value: '"Montserrat", "Segoe UI", system-ui, sans-serif', googleFamily: "Montserrat:wght@400;500;600;700" },
  { label: "Poppins", value: '"Poppins", "Segoe UI", system-ui, sans-serif', googleFamily: "Poppins:wght@400;500;600;700" },
  { label: "Source Sans 3", value: '"Source Sans 3", "Segoe UI", system-ui, sans-serif', googleFamily: "Source+Sans+3:wght@400;600;700" },
  { label: "Nunito", value: '"Nunito", "Segoe UI", system-ui, sans-serif', googleFamily: "Nunito:wght@400;600;700" },
  { label: "Work Sans", value: '"Work Sans", "Segoe UI", system-ui, sans-serif', googleFamily: "Work+Sans:wght@400;500;600;700" },
  { label: "Sistema (Segoe UI)", value: '"Segoe UI", system-ui, -apple-system, sans-serif' },
];

export const DEFAULT_FONT_LABEL = "Inter";
