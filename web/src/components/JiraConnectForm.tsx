import { useState } from "react";
import { Alert, Box, Button, Link, Stack, TextField, Typography } from "@mui/material";
import { ApiError, connectJira } from "../api/client";

interface JiraConnectFormProps {
  initialSiteUrl?: string;
  initialJiraEmail?: string;
  onConnected: (displayName?: string) => void;
}

export default function JiraConnectForm({ initialSiteUrl, initialJiraEmail, onConnected }: JiraConnectFormProps) {
  const [siteUrl, setSiteUrl] = useState(initialSiteUrl ?? "");
  const [jiraEmail, setJiraEmail] = useState(initialJiraEmail ?? "");
  const [apiToken, setApiToken] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault();
    setError(null);
    setSubmitting(true);
    try {
      const result = await connectJira(siteUrl.trim(), jiraEmail.trim(), apiToken.trim());
      onConnected(result.displayName);
    } catch (err) {
      setError(err instanceof ApiError ? err.message : "Error inesperado conectando con Jira.");
    } finally {
      setSubmitting(false);
    }
  }

  return (
    <Box component="form" onSubmit={handleSubmit}>
      <Stack spacing={2}>
        <Typography variant="body2" color="text.secondary">
          Generá un API token en{" "}
          <Link href="https://id.atlassian.com/manage-profile/security/api-tokens" target="_blank" rel="noreferrer">
            id.atlassian.com/manage-profile/security/api-tokens
          </Link>{" "}
          y pegalo acá junto con el email de tu cuenta de Atlassian.
        </Typography>

        <TextField
          label="URL de tu sitio Jira"
          placeholder="https://tuempresa.atlassian.net"
          value={siteUrl}
          onChange={(e) => setSiteUrl(e.target.value)}
          required
          fullWidth
        />
        <TextField
          label="Email de Atlassian"
          type="email"
          value={jiraEmail}
          onChange={(e) => setJiraEmail(e.target.value)}
          required
          fullWidth
        />
        <TextField
          label="API token"
          type="password"
          value={apiToken}
          onChange={(e) => setApiToken(e.target.value)}
          required
          fullWidth
        />

        {error && <Alert severity="error">{error}</Alert>}

        <Button type="submit" variant="contained" size="large" disabled={submitting} sx={{ py: 1.2 }}>
          Conectar
        </Button>
      </Stack>
    </Box>
  );
}
