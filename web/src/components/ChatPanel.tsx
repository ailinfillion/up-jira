import { useEffect, useRef, useState } from "react";
import { Alert, Box, Chip, CircularProgress, IconButton, Paper, Stack, TextField, Tooltip, Typography } from "@mui/material";
import SendIcon from "@mui/icons-material/Send";
import PlaylistAddIcon from "@mui/icons-material/PlaylistAdd";
import { ApiError, fetchSessionMessages, sendChatMessage, type ChatHistoryItem } from "../api/client";
import { useScrollTarget } from "../context/ScrollTargetContext";
import MessageBubble from "./MessageBubble";
import BatchLoadDialog from "./BatchLoadDialog";

const SUGGESTIONS = [
  "¿qué issues tengo asignados?",
  "¿cuántas horas cargué esta semana?",
  "¿cuáles son mis proyectos en Jira?",
  "listame las subtareas de KAN-1",
];

interface LocalMessage {
  id: string;
  role: "User" | "Assistant";
  content: string;
  pending?: boolean;
}

interface ChatPanelProps {
  sessionId: string;
}

export default function ChatPanel({ sessionId }: ChatPanelProps) {
  const [messages, setMessages] = useState<LocalMessage[]>([]);
  const [input, setInput] = useState("");
  const [sending, setSending] = useState(false);
  const [loadingHistory, setLoadingHistory] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [batchDialogOpen, setBatchDialogOpen] = useState(false);
  const bottomRef = useRef<HTMLDivElement>(null);
  const { setScrollElement } = useScrollTarget();

  useEffect(() => {
    setLoadingHistory(true);
    fetchSessionMessages(sessionId)
      .then((history: ChatHistoryItem[]) => setMessages(history.map((h) => ({ id: h.id, role: h.role, content: h.content }))))
      .catch((err) => setError(err instanceof Error ? err.message : "No se pudo cargar el historial."))
      .finally(() => setLoadingHistory(false));
  }, [sessionId]);

  useEffect(() => {
    bottomRef.current?.scrollIntoView({ behavior: "smooth" });
  }, [messages, sending]);

  async function handleSend(text: string, isBatch = false) {
    const trimmed = text.trim();
    if (!trimmed || sending) return;

    setError(null);
    setInput("");
    setMessages((prev) => [...prev, { id: `local-${Date.now()}`, role: "User", content: trimmed }]);
    setSending(true);

    try {
      const { reply } = await sendChatMessage(sessionId, trimmed, isBatch);
      setMessages((prev) => [...prev, { id: `local-${Date.now()}-r`, role: "Assistant", content: reply }]);
    } catch (err) {
      const message = err instanceof ApiError ? err.message : "Error inesperado hablando con el asistente.";
      setError(message);
    } finally {
      setSending(false);
    }
  }

  function handleKeyDown(e: React.KeyboardEvent<HTMLDivElement>) {
    if (e.key === "Enter" && !e.shiftKey) {
      e.preventDefault();
      void handleSend(input);
    }
  }

  return (
    <Box sx={{ flexGrow: 1, display: "flex", flexDirection: "column", minHeight: 0 }}>
      {/* El scroll va en el contenedor de ancho completo, así la scrollbar queda pegada al borde
          real del panel — no al borde del contenido centrado de adentro. */}
      <Box ref={setScrollElement} sx={{ flexGrow: 1, overflowY: "auto" }}>
        <Box sx={{ maxWidth: 760, mx: "auto", px: 2, py: 3 }}>
          {loadingHistory ? (
            <Stack sx={{ alignItems: "center", pt: 6 }}>
              <CircularProgress size={24} />
            </Stack>
          ) : messages.length === 0 ? (
            <Stack spacing={3} sx={{ alignItems: "center", pt: 6, textAlign: "center" }}>
              <Typography variant="h6">¿Qué horas cargamos hoy?</Typography>
              <Typography variant="body2" color="text.secondary" sx={{ maxWidth: 420 }}>
                Escribí en lenguaje natural qué trabajaste, en qué issue y cuánto tiempo — el asistente busca el
                issue en Jira y carga el worklog por vos. Para pegar el listado de varios días de una vez, usá el
                botón <PlaylistAddIcon fontSize="inherit" sx={{ verticalAlign: "text-bottom" }} /> de al lado del
                input (tiene su propio paso de revisión antes de mandar); si lo pegás directo acá, te va a pedir
                que uses ese botón.
              </Typography>
              <Stack direction="row" sx={{ flexWrap: "wrap", gap: 1, justifyContent: "center" }}>
                {SUGGESTIONS.map((s) => (
                  <Chip key={s} label={s} variant="outlined" onClick={() => void handleSend(s)} />
                ))}
              </Stack>
            </Stack>
          ) : (
            <Stack spacing={1.5}>
              {messages.map((m) => (
                <MessageBubble key={m.id} role={m.role} content={m.content} />
              ))}
              {sending && (
                <Box sx={{ display: "flex", justifyContent: "flex-start" }}>
                  <Paper
                    elevation={0}
                    sx={{ px: 2, py: 1.25, border: "1px solid", borderColor: "divider", borderRadius: 3 }}
                  >
                    <CircularProgress size={16} />
                  </Paper>
                </Box>
              )}
              <div ref={bottomRef} />
            </Stack>
          )}
        </Box>
      </Box>

      <Box sx={{ maxWidth: 760, width: "100%", mx: "auto", px: 2 }}>
        {error && (
          <Alert severity="error" onClose={() => setError(null)} sx={{ mb: 1.5 }}>
            {error}
          </Alert>
        )}

        <Paper
          elevation={0}
          sx={{
            display: "flex",
            alignItems: "flex-end",
            gap: 1,
            p: 1,
            mb: 2.5,
            border: "1px solid",
            borderColor: "divider",
            borderRadius: 3,
          }}
        >
          <Tooltip title="Cargar listado de horas (lote)">
            <IconButton onClick={() => setBatchDialogOpen(true)} sx={{ mb: 0.5 }}>
              <PlaylistAddIcon />
            </IconButton>
          </Tooltip>
          <TextField
            fullWidth
            multiline
            maxRows={6}
            placeholder="Ej: ¿Cuántas hs. tengo cargadas el día de hoy?"
            value={input}
            onChange={(e) => setInput(e.target.value)}
            onKeyDown={handleKeyDown}
            variant="standard"
            slotProps={{ input: { disableUnderline: true } }}
            sx={{ px: 1 }}
          />
          <IconButton
            color="primary"
            disabled={!input.trim() || sending}
            onClick={() => void handleSend(input)}
            sx={{ mb: 0.5 }}
          >
            <SendIcon />
          </IconButton>
        </Paper>
      </Box>

      <BatchLoadDialog
        open={batchDialogOpen}
        onClose={() => setBatchDialogOpen(false)}
        onConfirm={(text) => {
          setBatchDialogOpen(false);
          void handleSend(text, true);
        }}
      />
    </Box>
  );
}
