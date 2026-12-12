<script setup lang="ts">
import { nextTick, onBeforeUnmount, ref } from "vue";
import { EditorContent, useEditor } from "@tiptap/vue-3";
import StarterKit from "@tiptap/starter-kit";
import { Placeholder } from "@tiptap/extensions";
import { Bold, Code, Italic, Link as LinkIcon, List, ListOrdered, Unlink } from "@lucide/vue";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";

/**
 * A small editor for comments: the subset the server keeps for them (security#Rich text), so no
 * headings, checklists or images. Ctrl or Cmd + Enter submits.
 */
const props = withDefaults(defineProps<{
  content?: string;
  placeholder?: string;
  testid?: string;
  /** Esc cancels (editing an existing comment). Otherwise Esc only leaves the editor when it has text, so the panel doesn't close on it. */
  cancellable?: boolean;
}>(), {
  content: "",
  placeholder: "Write a comment…",
  testid: "comment-editor",
});
const emit = defineEmits<{
  /** On every change: the editor's HTML, or null when it is empty. */
  "update:content": [html: string | null];
  submit: [];
  cancel: [];
}>();

const editor = useEditor({
  content: props.content,
  extensions: [
    StarterKit.configure({
      heading: false,
      horizontalRule: false,
      link: {
        openOnClick: false,
        autolink: true,
        defaultProtocol: "https",
        protocols: ["mailto"],
        HTMLAttributes: { rel: "noopener noreferrer", target: "_blank", class: null },
      },
    }),
    Placeholder.configure({ placeholder: props.placeholder }),
  ],
  editorProps: {
    attributes: { class: "rich-text min-h-16 px-3 py-2 outline-none", "data-testid": props.testid },
    handleKeyDown: (_view, event) => {
      if (event.key === "Enter" && (event.ctrlKey || event.metaKey)) {
        emit("submit");
        return true;
      }
      if (event.key === "Escape" && (props.cancellable || !editor.value?.isEmpty)) {
        // Not on to the panel, which closes on Esc and would take the typed text with it.
        event.stopPropagation();
        if (props.cancellable) emit("cancel");
        else editor.value?.commands.blur();
        return true;
      }
      return false;
    },
  },
  onUpdate: ({ editor }) => emit("update:content", editor.isEmpty ? null : editor.getHTML()),
});
onBeforeUnmount(() => editor.value?.destroy());

function clear() {
  editor.value?.commands.clearContent(true);
}
function focus() {
  editor.value?.commands.focus("end");
}
defineExpose({ clear, focus });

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
  { label: "Bold", icon: Bold, active: () => !!editor.value?.isActive("bold"), run: () => editor.value?.chain().focus().toggleBold().run() },
  { label: "Italic", icon: Italic, active: () => !!editor.value?.isActive("italic"), run: () => editor.value?.chain().focus().toggleItalic().run() },
  { label: "Code", icon: Code, active: () => !!editor.value?.isActive("code"), run: () => editor.value?.chain().focus().toggleCode().run() },
  { label: "Bulleted list", icon: List, active: () => !!editor.value?.isActive("bulletList"), run: () => editor.value?.chain().focus().toggleBulletList().run() },
  { label: "Numbered list", icon: ListOrdered, active: () => !!editor.value?.isActive("orderedList"), run: () => editor.value?.chain().focus().toggleOrderedList().run() },
  { label: "Link", icon: LinkIcon, active: () => !!editor.value?.isActive("link"), run: openLink },
];
</script>

<template>
  <div class="rounded-md border focus-within:border-ring focus-within:ring-[3px] focus-within:ring-ring/50">
    <EditorContent :editor="editor" />
    <form v-if="linkOpen" class="flex items-center gap-2 border-t p-2" @submit.prevent="applyLink">
      <Input ref="linkInput" v-model="linkHref" type="text" inputmode="url" placeholder="https://…" class="h-8" aria-label="Link address" @keydown.esc.prevent.stop="linkOpen = false" />
      <Button type="submit" size="sm">Apply</Button>
      <Button v-if="editor?.isActive('link')" type="button" variant="ghost" size="icon" class="size-8" aria-label="Remove link" @click="removeLink">
        <Unlink class="size-4" />
      </Button>
    </form>
    <div v-if="editor" class="flex flex-wrap items-center gap-0.5 border-t p-1" role="toolbar" aria-label="Formatting">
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
      <div class="ml-auto flex items-center gap-2">
        <slot />
      </div>
    </div>
  </div>
</template>
