import { useState } from "react";
import { AppBar, Avatar, Box, Chip, IconButton, Slide, Stack, Toolbar, Tooltip, Typography, useScrollTrigger } from "@mui/material";
import { useColorScheme } from "@mui/material/styles";
import LogoutIcon from "@mui/icons-material/Logout";
import SettingsIcon from "@mui/icons-material/Settings";
import BoltIcon from "@mui/icons-material/Bolt";
import TextFieldsIcon from "@mui/icons-material/TextFields";
import LightModeOutlinedIcon from "@mui/icons-material/LightModeOutlined";
import DarkModeOutlinedIcon from "@mui/icons-material/DarkModeOutlined";
import type { ReactElement, ReactNode } from "react";
import { useAuth } from "../context/AuthContext";
import { useScrollTarget } from "../context/ScrollTargetContext";
import JiraSettingsDialog from "./JiraSettingsDialog";
import FontSettingsDialog from "./FontSettingsDialog";

const APPBAR_HEIGHT = 64;

function jiraLabel(siteUrl: string): string {
  try {
    return new URL(siteUrl).hostname;
  } catch {
    return siteUrl;
  }
}

function HideOnScroll({ children }: { children: ReactElement }) {
  const { scrollElement } = useScrollTarget();
  const trigger = useScrollTrigger({ target: scrollElement ?? undefined, threshold: 60 });
  return (
    <Slide appear={false} direction="down" in={!trigger}>
      {children}
    </Slide>
  );
}

export default function AppShell({ children }: { children: ReactNode }) {
  const { user, logout } = useAuth();
  const [settingsOpen, setSettingsOpen] = useState(false);
  const [fontDialogOpen, setFontDialogOpen] = useState(false);
  const { mode, setMode } = useColorScheme();
  const isDark = mode === "dark";

  return (
    <Box sx={{ height: "100dvh", display: "flex", flexDirection: "column" }}>
      <HideOnScroll>
        <AppBar position="fixed" color="transparent" elevation={0} sx={{ bgcolor: "background.default" }}>
          <Toolbar sx={{ gap: 2, minHeight: APPBAR_HEIGHT }}>
            <Stack direction="row" spacing={1} sx={{ alignItems: "center", flexGrow: 1 }}>
              <Box
                sx={{
                  width: 32,
                  height: 32,
                  borderRadius: 2,
                  bgcolor: "primary.main",
                  color: "primary.contrastText",
                  display: "flex",
                  alignItems: "center",
                  justifyContent: "center",
                }}
              >
                <BoltIcon fontSize="small" />
              </Box>
              <Typography variant="subtitle1" sx={{ fontWeight: 700 }}>
                UpJira
              </Typography>
            </Stack>

            {user?.jira && (
              <Chip
                size="small"
                variant="outlined"
                label={jiraLabel(user.jira.siteUrl)}
                onClick={() => setSettingsOpen(true)}
                sx={{ fontFamily: "inherit", borderColor: "divider", cursor: "pointer" }}
              />
            )}

            <Tooltip title="Tipografía">
              <IconButton size="small" onClick={() => setFontDialogOpen(true)}>
                <TextFieldsIcon fontSize="small" />
              </IconButton>
            </Tooltip>

            <Tooltip title={isDark ? "Cambiar a tema claro" : "Cambiar a tema oscuro"}>
              <IconButton size="small" onClick={() => setMode(isDark ? "light" : "dark")}>
                {isDark ? <LightModeOutlinedIcon fontSize="small" /> : <DarkModeOutlinedIcon fontSize="small" />}
              </IconButton>
            </Tooltip>

            {user && (
              <Stack direction="row" spacing={1} sx={{ alignItems: "center" }}>
                <Tooltip title="Conexión con Jira">
                  <IconButton size="small" onClick={() => setSettingsOpen(true)}>
                    <SettingsIcon fontSize="small" />
                  </IconButton>
                </Tooltip>
                <Avatar sx={{ width: 30, height: 30 }}>{user.name.charAt(0).toUpperCase()}</Avatar>
                <Typography variant="body2" color="text.secondary" sx={{ display: { xs: "none", sm: "block" } }}>
                  {user.name}
                </Typography>
                <Tooltip title="Cerrar sesión">
                  <IconButton size="small" onClick={logout}>
                    <LogoutIcon fontSize="small" />
                  </IconButton>
                </Tooltip>
              </Stack>
            )}
          </Toolbar>
        </AppBar>
      </HideOnScroll>

      <Box sx={{ minHeight: APPBAR_HEIGHT }} />

      <Box sx={{ flexGrow: 1, display: "flex", flexDirection: "column", minHeight: 0 }}>{children}</Box>

      <JiraSettingsDialog open={settingsOpen} onClose={() => setSettingsOpen(false)} />
      <FontSettingsDialog open={fontDialogOpen} onClose={() => setFontDialogOpen(false)} />
    </Box>
  );
}
