import {
  Dialog,
  DialogContent,
  DialogTitle,
  IconButton,
  MenuItem,
  Stack,
  TextField,
  Typography,
} from "@mui/material";
import CloseIcon from "@mui/icons-material/Close";
import { useFont } from "../context/FontContext";
import { FONT_OPTIONS } from "../theme/fonts";

interface FontSettingsDialogProps {
  open: boolean;
  onClose: () => void;
}

export default function FontSettingsDialog({ open, onClose }: FontSettingsDialogProps) {
  const { fontLabel, setFontLabel } = useFont();

  return (
    <Dialog open={open} onClose={onClose} maxWidth="xs" fullWidth>
      <DialogTitle sx={{ display: "flex", alignItems: "center", justifyContent: "space-between" }}>
        Tipografía
        <IconButton size="small" onClick={onClose}>
          <CloseIcon fontSize="small" />
        </IconButton>
      </DialogTitle>
      <DialogContent>
        <Stack spacing={2}>
          <Typography variant="body2" color="text.secondary">
            Elegí la tipografía de toda la interfaz.
          </Typography>
          <TextField
            select
            label="Fuente"
            value={fontLabel}
            onChange={(e) => setFontLabel(e.target.value)}
            fullWidth
          >
            {FONT_OPTIONS.map((f) => (
              <MenuItem key={f.label} value={f.label} sx={{ fontFamily: f.value }}>
                {f.label}
              </MenuItem>
            ))}
          </TextField>
        </Stack>
      </DialogContent>
    </Dialog>
  );
}
