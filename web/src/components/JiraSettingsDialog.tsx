import { Dialog, DialogContent, DialogTitle, IconButton } from "@mui/material";
import CloseIcon from "@mui/icons-material/Close";
import JiraConnectForm from "./JiraConnectForm";
import { useAuth } from "../context/AuthContext";

interface JiraSettingsDialogProps {
  open: boolean;
  onClose: () => void;
}

export default function JiraSettingsDialog({ open, onClose }: JiraSettingsDialogProps) {
  const { user, refresh } = useAuth();

  return (
    <Dialog open={open} onClose={onClose} maxWidth="xs" fullWidth>
      <DialogTitle sx={{ display: "flex", alignItems: "center", justifyContent: "space-between" }}>
        Conexión con Jira
        <IconButton size="small" onClick={onClose}>
          <CloseIcon fontSize="small" />
        </IconButton>
      </DialogTitle>
      <DialogContent>
        <JiraConnectForm
          initialSiteUrl={user?.jira?.siteUrl}
          initialJiraEmail={user?.jira?.jiraEmail}
          onConnected={() => {
            void refresh();
            onClose();
          }}
        />
      </DialogContent>
    </Dialog>
  );
}
