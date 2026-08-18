import { useState } from "react";
import {
  Box,
  Button,
  Dialog,
  DialogActions,
  DialogContent,
  DialogContentText,
  DialogTitle,
  IconButton,
  List,
  ListItemButton,
  ListItemText,
  Stack,
  Tooltip,
  Typography,
} from "@mui/material";
import AddCommentIcon from "@mui/icons-material/AddComment";
import DeleteOutlineIcon from "@mui/icons-material/DeleteOutlineOutlined";
import type { ChatSessionSummary } from "../api/client";

const SIDEBAR_WIDTH = 260;

interface ChatSidebarProps {
  open: boolean;
  sessions: ChatSessionSummary[];
  activeSessionId: string | null;
  onSelect: (sessionId: string) => void;
  onCreate: () => void;
  onDelete: (sessionId: string) => void;
}

export default function ChatSidebar({ open, sessions, activeSessionId, onSelect, onCreate, onDelete }: ChatSidebarProps) {
  const [pendingDelete, setPendingDelete] = useState<ChatSessionSummary | null>(null);

  return (
    <Box
      sx={{
        width: open ? SIDEBAR_WIDTH : 0,
        flexShrink: 0,
        overflow: "hidden",
        transition: (theme) => theme.transitions.create("width", { duration: 180 }),
      }}
    >
      <Box
        sx={{
          width: SIDEBAR_WIDTH,
          height: "100%",
          borderRight: "1px solid",
          borderColor: "divider",
          display: "flex",
          flexDirection: "column",
          minHeight: 0,
        }}
      >
        <Box sx={{ p: 1.5 }}>
          <Button fullWidth variant="text" startIcon={<AddCommentIcon />} onClick={onCreate} sx={{ justifyContent: "flex-start" }}>
            Nuevo chat
          </Button>
        </Box>

        <List sx={{ overflowY: "auto", flexGrow: 1, py: 0 }}>
          {sessions.length === 0 && (
            <Typography variant="body2" color="text.secondary" sx={{ px: 2, py: 1 }}>
              No tenés chats todavía.
            </Typography>
          )}
          {sessions.map((session) => (
            <Stack key={session.id} direction="row" sx={{ alignItems: "center" }}>
              <ListItemButton onClick={() => onSelect(session.id)} sx={{ py: 1, minWidth: 0 }}>
                <ListItemText
                  primary={session.title}
                  slotProps={{
                    primary: {
                      variant: "body2",
                      noWrap: true,
                      title: session.title,
                      sx: { fontWeight: session.id === activeSessionId ? 700 : 400 },
                    },
                  }}
                />
              </ListItemButton>
              <Tooltip title="Borrar chat">
                <IconButton size="small" sx={{ mr: 1 }} onClick={() => setPendingDelete(session)}>
                  <DeleteOutlineIcon fontSize="small" />
                </IconButton>
              </Tooltip>
            </Stack>
          ))}
        </List>

        <Dialog open={pendingDelete !== null} onClose={() => setPendingDelete(null)}>
          <DialogTitle>¿Borrar este chat?</DialogTitle>
          <DialogContent>
            <DialogContentText>
              Se va a borrar "{pendingDelete?.title}" junto con todos sus mensajes. No se puede deshacer.
            </DialogContentText>
          </DialogContent>
          <DialogActions>
            <Button onClick={() => setPendingDelete(null)}>Cancelar</Button>
            <Button
              color="error"
              variant="contained"
              onClick={() => {
                if (pendingDelete) onDelete(pendingDelete.id);
                setPendingDelete(null);
              }}
            >
              Borrar
            </Button>
          </DialogActions>
        </Dialog>
      </Box>
    </Box>
  );
}
