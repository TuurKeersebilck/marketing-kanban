<script setup lang="ts">
import { nextTick, onBeforeUnmount, ref, watch } from "vue";
import { EditorContent, useEditor } from "@tiptap/vue-3";
import StarterKit from "@tiptap/starter-kit";
import { TaskItem, TaskList } from "@tiptap/extension-list";
import { Placeholder } from "@tiptap/extensions";
import Image from "@tiptap/extension-image";
import FileHandler from "@tiptap/extension-file-handler";
import type { Editor } from "@tiptap/core";
import { INLINE_IMAGE_TYPES } from "@/services/attachments";
import {
  Bold,
  Code,
  Heading2,
  Heading3,
  Italic,
  Link as LinkIcon,
  List,
  ListChecks,
  ListOrdered,
  Unlink,
} from "@lucide/vue";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";

const props = defineProps<{
  /** HTML as the server has it; only read when `revision` changes (typing never round-trips through it). */
  content: string | null;
  /** Bump to put `content` into the editor: another ticket, a reload, someone else's change. */
  revision: number;
  editable: boolean;
  /** Uploads an image for the text and gives its address; without it, pasted and dropped files are ignored. */
  uploadImage?: (file: File) => Promise<string | null>;
}>();
const emit = defineEmits<{
  /** On every change: the editor's HTML, or null when it is empty. */
  "update:content": [html: string | null];
  /** Focus left the editor: a good moment to save. */
  blur: [];
  /** Files dropped or pasted that aren't images for the text: they become attachments of the ticket. */
  files: [files: File[]];
}>();

const editor = useEditor({
  content: props.content ?? "",
  editable: props.editable,
  extensions: [
    StarterKit.configure({
      heading: { levels: [1, 2, 3] },
      // The same attributes the server sets, so its copy and ours agree (security#Rich text).
      link: {
        openOnClick: false,
        autolink: true,
        defaultProtocol: "https",
        protocols: ["mailto"],
        HTMLAttributes: { rel: "noopener noreferrer", target: "_blank", class: null },
      },
    }),
    TaskList,
    TaskItem.configure({ nested: true }),
    Placeholder.configure({ placeholder: "Add a description…" }),
    // Only our own attachment URLs survive the server's sanitizer; anything else pasted disappears on save.
    Image.configure({ allowBase64: false }),
    FileHandler.configure({
      onPaste: (editor, files) => void insertFiles(editor, files, null),
      onDrop: (editor, files, pos) => void insertFiles(editor, files, pos),
    }),
  ],
  editorProps: { attributes: { class: "rich-text min-h-24 px-3 py-2 outline-none", "data-testid": "description-editor" } },
  onUpdate: ({ editor }) => emit("update:content", editor.isEmpty ? null : editor.getHTML()),
  onBlur: () => emit("blur"),
});

/** Images go into the text where they were dropped (or at the cursor), one after the other; other files to the list. */
async function insertFiles(editor: Editor, files: File[], pos: number | null) {
  if (!props.editable || !props.uploadImage) return;
  const images = files.filter((f) => INLINE_IMAGE_TYPES.includes(f.type));
  const others = files.filter((f) => !INLINE_IMAGE_TYPES.includes(f.type));
  if (others.length) emit("files", others);
  const revision = props.revision;
  for (const file of images) {
    const src = await props.uploadImage(file);
    // Another ticket (or a reload) is in the editor now: the image belongs to the one it was pasted into.
    if (!src || editor.isDestroyed || props.revision !== revision) continue;
    const image = { type: "image", attrs: { src, alt: file.name } };
    if (pos === null) editor.chain().focus().insertContent(image).run();
    else editor.chain().focus().insertContentAt(Math.min(pos, editor.state.doc.content.size), image).run();
    pos = null; // the next image after this one, at the cursor
  }
}

watch(
  () => props.revision,
  () => editor.value?.commands.setContent(props.content ?? "", { emitUpdate: false }),
);
watch(
  () => props.editable,
  (editable) => editor.value?.setEditable(editable, false),
);
onBeforeUnmount(() => editor.value?.destroy());

const linkOpen = ref(false);
const linkHref = ref("");
const linkInput = ref<InstanceType<typeof Input> | null>(null);

function openLink() {
  linkHref.value = editor.value?.getAttributes("link").href ?? "";
  linkOpen.value = true;
  void nextTick(() => (linkInput.value?.$el as HTMLInputElement | undefined)?.focus());
}

function applyLink() {
  const href = linkHref.value.trim();
  const chain = editor.value?.chain().focus().extendMarkRange("link");
  if (!chain) return;
  if (href) chain.setLink({ href: /^(https?:|mailto:)/i.test(href) ? href : `https://${href}` }).run();
  else chain.unsetLink().run();
  linkOpen.value = false;
}

function removeLink() {
  editor.value?.chain().focus().extendMarkRange("link").unsetLink().run();
  linkOpen.value = false;
}

type Action = { label: string; icon: typeof Bold; active: () => boolean; run: () => void };
const actions: Action[] = [
  { label: "Heading", icon: Heading2, active: () => !!editor.value?.isActive("heading", { level: 2 }), run: () => editor.value?.chain().focus().toggleHeading({ level: 2 }).run() },
  { label: "Subheading", icon: Heading3, active: () => !!editor.value?.isActive("heading", { level: 3 }), run: () => editor.value?.chain().focus().toggleHeading({ level: 3 }).run() },
  { label: "Bold", icon: Bold, active: () => !!editor.value?.isActive("bold"), run: () => editor.value?.chain().focus().toggleBold().run() },
  { label: "Italic", icon: Italic, active: () => !!editor.value?.isActive("italic"), run: () => editor.value?.chain().focus().toggleItalic().run() },
  { label: "Code", icon: Code, active: () => !!editor.value?.isActive("code"), run: () => editor.value?.chain().focus().toggleCode().run() },
  { label: "Bulleted list", icon: List, active: () => !!editor.value?.isActive("bulletList"), run: () => editor.value?.chain().focus().toggleBulletList().run() },
  { label: "Numbered list", icon: ListOrdered, active: () => !!editor.value?.isActive("orderedList"), run: () => editor.value?.chain().focus().toggleOrderedList().run() },
  { label: "Checklist", icon: ListChecks, active: () => !!editor.value?.isActive("taskList"), run: () => editor.value?.chain().focus().toggleTaskList().run() },
];
</script>

<template>
  <div class="rounded-md border focus-within:border-ring focus-within:ring-[3px] focus-within:ring-ring/50" :class="{ 'border-transparent focus-within:ring-0': !editable }">
    <div v-if="editable && editor" class="flex flex-wrap items-center gap-0.5 border-b p-1" role="toolbar" aria-label="Formatting">
      <Button
        v-for="a in actions"
        :key="a.label"
        type="button"
        variant="ghost"
        size="icon"
        class="size-7"
        :class="{ 'bg-accent text-accent-foreground': a.active() }"
        :aria-label="a.label"
        :aria-pressed="a.active()"
        :title="a.label"
        @mousedown.prevent
        @click="a.run"
      >
        <component :is="a.icon" class="size-4" />
      </Button>
      <Button
        type="button"
        variant="ghost"
        size="icon"
        class="size-7"
        :class="{ 'bg-accent text-accent-foreground': editor.isActive('link') }"
        aria-label="Link"
        title="Link"
        data-testid="description-link"
        @mousedown.prevent
        @click="openLink"
      >
        <LinkIcon class="size-4" />
      </Button>
    </div>
    <form v-if="linkOpen && editable" class="flex items-center gap-2 border-b p-2" data-testid="description-link-form" @submit.prevent="applyLink">
      <Input ref="linkInput" v-model="linkHref" type="text" inputmode="url" placeholder="https://…" class="h-8" aria-label="Link address" @keydown.esc.prevent="linkOpen = false" />
      <Button type="submit" size="sm">Apply</Button>
      <Button v-if="editor?.isActive('link')" type="button" variant="ghost" size="icon" class="size-8" aria-label="Remove link" @click="removeLink">
        <Unlink class="size-4" />
      </Button>
    </form>
    <EditorContent :editor="editor" />
  </div>
</template>

<style>
/* Tiptap content: not scoped, the editor renders it outside this component's template. */
.rich-text { font-size: 0.875rem; line-height: 1.5; overflow-wrap: anywhere; }
.rich-text > * + * { margin-top: 0.5rem; }
.rich-text h1 { font-size: 1.25rem; font-weight: 600; }
.rich-text h2 { font-size: 1.125rem; font-weight: 600; }
.rich-text h3 { font-size: 1rem; font-weight: 600; }
.rich-text ul { list-style: disc; padding-left: 1.25rem; }
.rich-text ol { list-style: decimal; padding-left: 1.25rem; }
.rich-text ul[data-type="taskList"] { list-style: none; padding-left: 0; }
.rich-text ul[data-type="taskList"] li { display: flex; gap: 0.5rem; align-items: flex-start; }
.rich-text ul[data-type="taskList"] li > label { margin-top: 0.2rem; }
.rich-text ul[data-type="taskList"] li > div { flex: 1; }
.rich-text ul[data-type="taskList"] li[data-checked="true"] > div { text-decoration: line-through; color: var(--muted-foreground); }
.rich-text a { color: var(--primary); text-decoration: underline; }
.rich-text code { border-radius: 0.25rem; background: var(--muted); padding: 0.1rem 0.25rem; font-size: 0.8125rem; }
.rich-text pre { border-radius: 0.375rem; background: var(--muted); padding: 0.5rem 0.75rem; overflow-x: auto; }
.rich-text pre code { background: none; padding: 0; }
.rich-text blockquote { border-left: 3px solid var(--border); padding-left: 0.75rem; color: var(--muted-foreground); }
.rich-text hr { border-color: var(--border); }
.rich-text img { max-width: 100%; height: auto; border-radius: 0.375rem; }
.rich-text img.ProseMirror-selectednode { outline: 2px solid var(--ring); }
.rich-text p.is-editor-empty:first-child::before {
  content: attr(data-placeholder);
  float: left;
  height: 0;
  pointer-events: none;
  color: var(--muted-foreground);
}
</style>
