const API_URL = import.meta.env.VITE_API_URL ?? "http://localhost:5209";

const TOKEN_STORAGE_KEY = "upjira_token";

export function getStoredToken(): string | null {
  return localStorage.getItem(TOKEN_STORAGE_KEY);
}

export function storeToken(token: string) {
  localStorage.setItem(TOKEN_STORAGE_KEY, token);
}

export function clearToken() {
  localStorage.removeItem(TOKEN_STORAGE_KEY);
}

export class ApiError extends Error {
  status: number;

  constructor(message: string, status: number) {
    super(message);
    this.status = status;
  }
}

async function apiFetch<T>(path: string, init?: RequestInit): Promise<T> {
  const token = getStoredToken();
  const response = await fetch(`${API_URL}${path}`, {
    ...init,
    headers: {
      "Content-Type": "application/json",
      ...(token ? { Authorization: `Bearer ${token}` } : {}),
      ...init?.headers,
    },
  });

  if (response.status === 401) {
    clearToken();
    throw new ApiError("Sesión expirada, iniciá sesión de nuevo.", 401);
  }

  if (!response.ok) {
    const body = await response.json().catch(() => ({}) as { error?: string });
    throw new ApiError(body.error ?? `Error ${response.status}`, response.status);
  }

  if (response.status === 204) return undefined as T;
  return (await response.json()) as T;
}

export interface JiraStatus {
  connected: boolean;
  siteUrl?: string;
  jiraEmail?: string;
  displayName?: string;
}

export interface MeResponse {
  id: string;
  email: string;
  name: string;
  jira: { siteUrl: string; jiraEmail: string } | null;
}

export interface ChatHistoryItem {
  id: string;
  role: "User" | "Assistant";
  content: string;
  createdAt: string;
}

export interface ChatSessionSummary {
  id: string;
  title: string;
  createdAt: string;
}

export function login(email: string, password: string): Promise<{ token: string }> {
  return apiFetch<{ token: string }>("/api/auth/login", {
    method: "POST",
    body: JSON.stringify({ email, password }),
  });
}

export function register(email: string, password: string, name: string): Promise<{ token: string }> {
  return apiFetch<{ token: string }>("/api/auth/register", {
    method: "POST",
    body: JSON.stringify({ email, password, name }),
  });
}

export function fetchMe(): Promise<MeResponse> {
  return apiFetch<MeResponse>("/api/auth/me");
}

export function fetchJiraConnection(): Promise<JiraStatus> {
  return apiFetch<JiraStatus>("/api/jira-connection");
}

export function connectJira(siteUrl: string, jiraEmail: string, apiToken: string): Promise<JiraStatus> {
  return apiFetch<JiraStatus>("/api/jira-connection", {
    method: "PUT",
    body: JSON.stringify({ siteUrl, jiraEmail, apiToken }),
  });
}

export function disconnectJira(): Promise<void> {
  return apiFetch<void>("/api/jira-connection", { method: "DELETE" });
}

export function fetchChatSessions(): Promise<ChatSessionSummary[]> {
  return apiFetch<ChatSessionSummary[]>("/api/chat/sessions");
}

export function createChatSession(): Promise<ChatSessionSummary> {
  return apiFetch<ChatSessionSummary>("/api/chat/sessions", { method: "POST" });
}

export function deleteChatSession(sessionId: string): Promise<void> {
  return apiFetch<void>(`/api/chat/sessions/${sessionId}`, { method: "DELETE" });
}

export function fetchSessionMessages(sessionId: string): Promise<ChatHistoryItem[]> {
  return apiFetch<ChatHistoryItem[]>(`/api/chat/sessions/${sessionId}/messages`);
}

export function sendChatMessage(
  sessionId: string,
  message: string,
  isBatch = false,
): Promise<{ reply: string }> {
  return apiFetch<{ reply: string }>("/api/chat", {
    method: "POST",
    body: JSON.stringify({ sessionId, message, isBatch }),
  });
}
