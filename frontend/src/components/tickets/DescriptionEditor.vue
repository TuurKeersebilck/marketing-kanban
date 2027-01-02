<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, ref, watch } from "vue";
import { EditorContent, useEditor } from "@tiptap/vue-3";
import StarterKit from "@tiptap/starter-kit";
import { TaskItem, TaskList } from "@tiptap/extension-list";
import { Placeholder } from "@tiptap/extensions";
import Image from "@tiptap/extension-image";
import FileHandler from "@tiptap/extension-file-handler";
import type { Editor } from "@tiptap/core";
import { LINK_OPTIONS, TypedLinks, finishLinks, finishedHTML, openLinkOnClick } from "@/lib/editorLinks";
import { tablesToLines } from "@/lib/pastedTables";
import { INLINE_IMAGE_TYPES } from "@/services/attachments";
import type { DescriptionTemplate } from "@/services/descriptionTemplates";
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
  /**
   * Show the field's box even when not editable. Editable, it always has the comment box's look (border,
   * toolbar shown): an empty description must look like a field to click into. Read only, it is plain text.
   */
  framed?: boolean;
  /** A text that isn't a ticket's (#239): no checklists or images, and a pasted table becomes lines of text. */
  basic?: boolean;
  placeholder?: string;
  /** What it is, for screen readers. */
  label?: string;
  /** Texts to start from (#192), offered while there is nothing in it. */
  templates?: DescriptionTemplate[];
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
      link: LINK_OPTIONS,
    }),
    TypedLinks,
    Placeholder.configure({ placeholder: props.placeholder ?? "Add a description…" }),
    ...(props.basic
      ? []
      : [
          TaskList,
          TaskItem.configure({ nested: true }),
          // Only our own attachment URLs survive the server's sanitizer; anything else pasted disappears on save.
          Image.configure({ allowBase64: false }),
          FileHandler.configure({
            onPaste: (editor, files) => void insertFiles(editor, files, null),
            onDrop: (editor, files, pos) => void insertFiles(editor, files, pos),
          }),
        ]),
  ],
  editorProps: {
    handleClick: openLinkOnClick,
    transformPastedHTML: (html) => (props.basic ? tablesToLines(html) : html), attributes: () => ({ class: "rich-text min-h-20 px-3 pt-2.5 pb-1 outline-none [&:not(:focus)>p:not(:first-child):last-child:has(>br.ProseMirror-trailingBreak:only-child)]:hidden", "data-testid": "description-editor", role: "textbox", "aria-multiline": "true", "aria-label": props.label ?? "Description", "aria-readonly": String(!props.editable) }),
  },
  onUpdate: ({ editor }) => emit("update:content", editor.isEmpty ? null : finishedHTML(editor)),
  onBlur: ({ editor }) => {
    finishLinks(editor.view); // first: the blur saves
    emit("blur");
  },
});

/** Images on their way into the text. */
const uploading = ref(0);
/** Images go into the text where they were dropped (or at the cursor), one after the other; other files to the list. */
async function insertFiles(editor: Editor, files: File[], pos: number | null) {
  if (!props.editable || !props.uploadImage) return;
  const images = files.filter((f) => INLINE_IMAGE_TYPES.includes(f.type));
  const others = files.filter((f) => !INLINE_IMAGE_TYPES.includes(f.type));
  if (others.length) emit("files", others);
  const revision = props.revision;
  for (const file of images) {
    uploading.value++;
    const src = await props.uploadImage(file).finally(() => uploading.value--);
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
/** For a parent that saves while the cursor is still in the text, so before a blur. */
defineExpose({ finish: () => editor.value && finishLinks(editor.value.view) });

/** Only while empty, and with no image on its way into it, so a template never replaces or mixes with what someone put in. */
const offered = computed(() => (props.editable && !uploading.value && editor.value?.isEmpty ? (props.templates ?? []) : []));
/** A copy in the editor, as if typed: it saves like any text, and undo brings the empty description back. */
function startFrom(template: DescriptionTemplate) {
  if (!editor.value?.isEmpty) return;
  editor.value.commands.setContent(template.body);
  editor.value.commands.focus("start"); // on its own: in one chain it compares with the caret from before, and stays at the end
}

const linkOpen = ref(false);
const linkHref = ref("");
const linkInput = ref<InstanceType<typeof Input> | null>(null);

function openLink() {
  if (editor.value) finishLinks(editor.value.view); // or it shows the address from before the last words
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
  ...(props.basic ? [] : [{ label: "Checklist", icon: ListChecks, active: () => !!editor.value?.isActive("taskList"), run: () => editor.value?.chain().focus().toggleTaskList().run() }]),
];
</script>

<template>
  <!--
    Editable: the same box as the comment editor (CommentEditor.vue), toolbar always shown under the text,
    sticky so it stays in reach in a long text. Read only (archived, no permission): plain text, no box.
  -->
  <div
    class="group/editor relative rounded-xl border transition-[border-color,box-shadow]"
    :class="[
      editable || framed
        ? 'border-input bg-card shadow-card focus-within:border-ring/70 focus-within:ring-3 focus-within:ring-ring/20'
        : '-mx-3 border-transparent',
      // Room to write in the ticket (#191); a dialog and plain text stay compact.
      // The templates take part of that room, so nothing moves when they go.
      editable && !framed && 'flex flex-col [&>:first-child]:flex [&>:first-child]:min-h-40 [&>:first-child]:flex-col [&_.ProseMirror]:flex-1',
    ]"
  >
    <div>
      <EditorContent :editor="editor" class="flex flex-1 flex-col" />
      <div v-if="offered.length" class="flex flex-wrap items-center gap-1.5 px-3 pt-1 pb-2" role="group" aria-label="Start from a template" data-testid="description-templates">
        <span class="mr-0.5 text-xs text-muted-foreground" aria-hidden="true">Start from:</span>
        <Button
          v-for="template in offered"
          :key="template.id"
          type="button"
          variant="outline"
          size="sm"
          class="h-7 max-w-full rounded-full px-3 text-xs"
          @mousedown.prevent
          @click="startFrom(template)"
        >
          <span class="truncate">{{ template.name }}</span>
        </Button>
      </div>
    </div>
    <!-- Not a form: the dialogs with this editor in them are one, and would be sent along with it. -->
    <div v-if="linkOpen && editable" class="flex items-center gap-2 border-t p-2" role="group" aria-label="Link" data-testid="description-link-form">
      <Input ref="linkInput" v-model="linkHref" type="text" inputmode="url" placeholder="https://…" class="h-8" aria-label="Link address" @keydown.enter.prevent="applyLink" @keydown.esc.prevent="linkOpen = false" />
      <Button type="button" size="sm" @click="applyLink">Apply</Button>
      <Button v-if="editor?.isActive('link')" type="button" variant="ghost" size="icon" class="size-8" aria-label="Remove link" @click="removeLink">
        <Unlink class="size-4" />
      </Button>
    </div>
    <div
      v-if="editable && editor"
      class="sticky bottom-0 flex flex-wrap items-center gap-0.5 rounded-b-xl bg-card/95 px-1.5 pt-0.5 pb-1.5 backdrop-blur-sm"
      role="toolbar"
      aria-label="Formatting"
    >
      <Button
        v-for="a in actions"
        :key="a.label"
        type="button"
        variant="ghost"
        size="icon"
        class="size-8 text-muted-foreground hover:text-foreground"
        :class="{ 'bg-highlight/60 text-highlight-foreground hover:bg-highlight/70 hover:text-highlight-foreground dark:bg-highlight/15 dark:text-highlight dark:hover:bg-highlight/25 dark:hover:text-highlight': a.active() }"
        :aria-label="a.label"
        :aria-pressed="a.active()"
        :title="a.label"
        @mousedown.prevent
        @click="a.run"
      >
        <component :is="a.icon" class="size-4" />
      </Button>
      <span class="mx-1 h-4 w-px bg-border" aria-hidden="true" />
      <Button
        type="button"
        variant="ghost"
        size="icon"
        class="size-8 text-muted-foreground hover:text-foreground"
        :class="{ 'bg-highlight/60 text-highlight-foreground hover:bg-highlight/70 hover:text-highlight-foreground dark:bg-highlight/15 dark:text-highlight dark:hover:bg-highlight/25 dark:hover:text-highlight': editor.isActive('link') }"
        aria-label="Link"
        title="Link"
        data-testid="description-link"
        @mousedown.prevent
        @click="openLink"
      >
        <LinkIcon class="size-4" />
      </Button>
    </div>
  </div>
</template>
