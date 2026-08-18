import { Box, Paper, Stack, Typography } from "@mui/material";
import LinkIcon from "@mui/icons-material/Link";
import JiraConnectForm from "./JiraConnectForm";
import { useAuth } from "../context/AuthContext";

export default function JiraConnectGate() {
  const { refresh } = useAuth();

  return (
    <Box sx={{ flexGrow: 1, display: "flex", alignItems: "center", justifyContent: "center", px: 2 }}>
      <Paper
        elevation={0}
        sx={{ p: 5, maxWidth: 460, width: "100%", border: "1px solid", borderColor: "divider" }}
      >
        <Stack spacing={3} sx={{ alignItems: "center" }}>
          <Box
            sx={{
              width: 56,
              height: 56,
              borderRadius: 3,
              bgcolor: "primary.main",
              color: "primary.contrastText",
              display: "flex",
              alignItems: "center",
              justifyContent: "center",
            }}
          >
            <LinkIcon fontSize="large" />
          </Box>

          <Box sx={{ textAlign: "center" }}>
            <Typography variant="h6" gutterBottom>
              Conectá tu Jira
            </Typography>
            <Typography variant="body2" color="text.secondary">
              Antes de cargar horas necesitamos tu API token de Jira Cloud.
            </Typography>
          </Box>

          <Box sx={{ width: "100%" }}>
            <JiraConnectForm onConnected={() => void refresh()} />
          </Box>
        </Stack>
      </Paper>
    </Box>
  );
}
