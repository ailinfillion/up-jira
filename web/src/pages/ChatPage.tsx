import { useCallback, useEffect, useState } from "react";
import { Box, CircularProgress, IconButton, Stack, Tooltip } from "@mui/material";
import ChevronLeftIcon from "@mui/icons-material/ChevronLeft";
import ChevronRightIcon from "@mui/icons-material/ChevronRight";
import AppShell from "../components/AppShell";
import ChatPanel from "../components/ChatPanel";
import ChatSidebar from "../components/ChatSidebar";
import JiraConnectGate from "../components/JiraConnectGate";
import { useAuth } from "../context/AuthContext";
import {
  createChatSession,
  deleteChatSession,
  fetchChatSessions,
  type ChatSessionSummary,
} from "../api/client";

const SIDEBAR_OPEN_STORAGE_KEY = "upjira_sidebar_open";
const SIDEBAR_WIDTH = 260;

export default function ChatPage() {
  const { user } = useAuth();
  const [sessions, setSessions] = useState<ChatSessionSummary[]>([]);
  const [activeSessionId, setActiveSessionId] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const [sidebarOpen, setSidebarOpen] = useState(() => localStorage.getItem(SIDEBAR_OPEN_STORAGE_KEY) !== "false");

  const loadSessions = useCallback(async () => {
    setLoading(true);
    try {
      const list = await fetchChatSessions();
      if (list.length === 0) {
        const created = await createChatSession();
        setSessions([created]);
        setActiveSessionId(created.id);
      } else {
        setSessions(list);
        setActiveSessionId((current) => current ?? list[0].id);
      }
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    if (user?.jira) void loadSessions();
  }, [user?.jira, loadSessions]);

  function toggleSidebar() {
    setSidebarOpen((prev) => {
      const next = !prev;
      localStorage.setItem(SIDEBAR_OPEN_STORAGE_KEY, String(next));
      return next;
    });
  }

  async function handleCreate() {
    const created = await createChatSession();
    setSessions((prev) => [created, ...prev]);
    setActiveSessionId(created.id);
  }

  async function handleDelete(sessionId: string) {
    await deleteChatSession(sessionId);
    setSessions((prev) => {
      const next = prev.filter((s) => s.id !== sessionId);
      if (activeSessionId === sessionId) {
        if (next.length > 0) {
          setActiveSessionId(next[0].id);
        } else {
          void handleCreate();
        }
      }
      return next;
    });
  }

  if (!user?.jira) {
    return (
      <AppShell>
        <JiraConnectGate />
      </AppShell>
    );
  }

  return (
    <AppShell>
      {loading || !activeSessionId ? (
        <Stack sx={{ flexGrow: 1, alignItems: "center", justifyContent: "center" }}>
          <CircularProgress size={24} />
        </Stack>
      ) : (
        <Box sx={{ flexGrow: 1, display: "flex", minHeight: 0, position: "relative" }}>
          <ChatSidebar
            open={sidebarOpen}
            sessions={sessions}
            activeSessionId={activeSessionId}
            onSelect={setActiveSessionId}
            onCreate={() => void handleCreate()}
            onDelete={(id) => void handleDelete(id)}
          />

          <Tooltip title={sidebarOpen ? "Ocultar chats" : "Mostrar chats"}>
            <IconButton
              size="small"
              onClick={toggleSidebar}
              sx={{
                position: "absolute",
                top: 12,
                left: sidebarOpen ? SIDEBAR_WIDTH - 14 : 6,
                zIndex: 2,
                width: 28,
                height: 28,
                bgcolor: "background.paper",
                border: "1px solid",
                borderColor: "divider",
                boxShadow: 1,
                transition: (theme) => theme.transitions.create("left", { duration: 180 }),
                "&:hover": { bgcolor: "background.paper" },
              }}
            >
              {sidebarOpen ? <ChevronLeftIcon fontSize="small" /> : <ChevronRightIcon fontSize="small" />}
            </IconButton>
          </Tooltip>

          <ChatPanel key={activeSessionId} sessionId={activeSessionId} />
        </Box>
      )}
    </AppShell>
  );
}
