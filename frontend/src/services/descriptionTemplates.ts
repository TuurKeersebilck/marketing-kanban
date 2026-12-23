import { api } from "./api";

/** A text to start a ticket's description from (#192). */
export interface DescriptionTemplate {
  id: string;
  name: string;
  /** Sanitized HTML, like a description; never with images. */
  body: string;
}

export const TEMPLATE_MAX_NAME = 50;
export const TEMPLATE_MAX_PER_BOARD = 20;

export const descriptionTemplateService = {
  /** By name; for everyone on the board. */
  async list(boardId: string): Promise<DescriptionTemplate[]> {
    return (await api.get<DescriptionTemplate[]>(`/boards/${boardId}/description-templates`)).data;
  },
  async create(boardId: string, name: string, body: string): Promise<DescriptionTemplate> {
    return (await api.post<DescriptionTemplate>(`/boards/${boardId}/description-templates`, { name, body })).data;
  },
  async update(boardId: string, templateId: string, name: string, body: string): Promise<DescriptionTemplate> {
    return (await api.put<DescriptionTemplate>(`/boards/${boardId}/description-templates/${templateId}`, { name, body })).data;
  },
  async remove(boardId: string, templateId: string): Promise<void> {
    await api.delete(`/boards/${boardId}/description-templates/${templateId}`);
  },
};
