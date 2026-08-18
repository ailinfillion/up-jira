import { useState } from "react";
import {
  Alert,
  Button,
  Dialog,
  DialogActions,
  DialogContent,
  DialogTitle,
  Paper,
  TextField,
  Typography,
} from "@mui/material";

interface BatchLoadDialogProps {
  open: boolean;
  onClose: () => void;
  onConfirm: (text: string) => void;
}

export default function BatchLoadDialog({ open, onClose, onConfirm }: BatchLoadDialogProps) {
  const [text, setText] = useState("");
  const [step, setStep] = useState<"edit" | "review">("edit");

  function handleClose() {
    setStep("edit");
    setText("");
    onClose();
  }

  function handleConfirm() {
    const trimmed = text.trim();
    if (!trimmed) return;
    onConfirm(trimmed);
    setStep("edit");
    setText("");
  }

  return (
    <Dialog open={open} onClose={handleClose} maxWidth="sm" fullWidth>
      <DialogTitle>Cargar listado de horas</DialogTitle>
      <DialogContent>
        {step === "edit" ? (
          <>
            <Typography variant="body2" color="text.secondary" sx={{ mb: 2 }}>
              Pegá el listado de la semana: un día por bloque, y por línea el nombre de la subtarea,
              la tarea padre entre paréntesis, las horas, y el tipo de subtarea entre paréntesis.
            </Typography>
            <TextField
              autoFocus
              fullWidth
              multiline
              minRows={10}
              maxRows={18}
              placeholder={"miércoles 5/8:\nSubtarea 1  (KAN-1)  4h  (Subtarea)\n..."}
              value={text}
              onChange={(e) => setText(e.target.value)}
              sx={{ fontFamily: "monospace" }}
            />
          </>
        ) : (
          <>
            <Alert severity="warning" sx={{ mb: 2 }}>
              Revisá el listado antes de mandarlo — una vez confirmado, se procesa y carga en Jira.
            </Alert>
            <Paper
              variant="outlined"
              sx={{ p: 2, whiteSpace: "pre-wrap", fontFamily: "monospace", fontSize: "0.85rem", maxHeight: 360, overflowY: "auto" }}
            >
              {text}
            </Paper>
          </>
        )}
      </DialogContent>
      <DialogActions>
        {step === "edit" ? (
          <>
            <Button onClick={handleClose}>Cancelar</Button>
            <Button variant="contained" disabled={!text.trim()} onClick={() => setStep("review")}>
              Revisar
            </Button>
          </>
        ) : (
          <>
            <Button onClick={() => setStep("edit")}>Volver a editar</Button>
            <Button variant="contained" onClick={handleConfirm}>
              Confirmar y enviar
            </Button>
          </>
        )}
      </DialogActions>
    </Dialog>
  );
}
