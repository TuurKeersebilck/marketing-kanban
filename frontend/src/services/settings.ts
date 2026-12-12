import { api } from "./api";

export const settingsService = {
  /** Queues a test email to the signed-in admin. Returns the address it goes to. */
  async sendTestEmail(): Promise<{ to: string }> {
    return (await api.post<{ to: string }>("/settings/email/test")).data;
  },
};
