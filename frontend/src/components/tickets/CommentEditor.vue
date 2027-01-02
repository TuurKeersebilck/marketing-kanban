<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, reactive, ref } from "vue";
import { EditorContent, useEditor } from "@tiptap/vue-3";
import StarterKit from "@tiptap/starter-kit";
import { Placeholder } from "@tiptap/extensions";
import Mention from "@tiptap/extension-mention";
import type { SuggestionKeyDownProps, SuggestionProps } from "@tiptap/suggestion";
import { LINK_OPTIONS, TypedLinks, finishLinks, finishedHTML, openLinkOnClick } from "@/lib/editorLinks";
import type { UserRef } from "@/services/tickets";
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
  /** Who `@` offers (#94): people who can be on the board, as for assignees. None: no mentions. */
  people?: UserRef[];
}>(), {
  people: () => [],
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

/**
 * The `@` picker (#94). Drawn inside this component, not in a popover on the body: the ticket panel is a
 * modal, and its focus trap and outside-click handling would fight anything outside it.
 */
type Suggest = { open: boolean; query: string; items: UserRef[]; index: number; left: number; top: number; pick: ((u: UserRef) => void) | null };
const suggest = reactive<Suggest>({ open: false, query: "", items: [], index: 0, left: 0, top: 0, pick: null });
/**
 * Names have spaces ("Bea Peeters"), so the query may too. Once nobody matches and a space was typed,
 * it's just a sentence after an "@": the list hides (the next "@" starts a new one).
 */
const listShown = computed(() => suggest.open && props.people.length > 0 && (suggest.items.length > 0 || !/\s/.test(suggest.query)));
const root = ref<HTMLElement | null>(null);
const MAX_SUGGESTIONS = 8;

function showSuggest(p: SuggestionProps<UserRef, { id: string; label: string }>) {
  suggest.items = p.items;
  suggest.query = p.query;
  suggest.index = Math.min(suggest.index, Math.max(p.items.length - 1, 0));
  suggest.pick = (u) => p.command({ id: u.id, label: u.displayName });
  const rect = p.clientRect?.();
  const box = root.value?.getBoundingClientRect();
  if (rect && box) {
    suggest.left = Math.max(0, Math.min(rect.left - box.left, box.width - 224));
    suggest.top = rect.bottom - box.top + 4;
  }
  suggest.open = true;
}
function suggestKey({ event }: SuggestionKeyDownProps) {
  if (!listShown.value) return false;
  if (event.key === "Escape") {
    suggest.open = false;
    return true;
  }
  if (!suggest.items.length) return false;
  if (event.key === "ArrowDown" || event.key === "ArrowUp") {
    const step = event.key === "ArrowDown" ? 1 : -1;
    suggest.index = (suggest.index + step + suggest.items.length) % suggest.items.length;
    return true;
  }
  if ((event.key === "Enter" && !event.ctrlKey && !event.metaKey) || event.key === "Tab") {
    const user = suggest.items[suggest.index];
    if (user) suggest.pick?.(user);
    return true;
  }
  return false;
}

/** Server-sent mentions carry no data-label: the name is the text after "@". */
const BoardMention = Mention.extend({
  addAttributes() {
    return {
      ...this.parent?.(),
      label: {
        default: null,
        parseHTML: (el: HTMLElement) => el.getAttribute("data-label") ?? el.textContent?.replace(/^@/, "") ?? null,
        renderHTML: (attrs: { label?: string | null }) => (attrs.label ? { "data-label": attrs.label } : {}),
      },
    };
  },
});

const editor = useEditor({
  content: props.content,
  extensions: [
    StarterKit.configure({
      heading: false,
      horizontalRule: false,
      link: LINK_OPTIONS,
    }),
    TypedLinks,
    Placeholder.configure({ placeholder: props.placeholder }),
    BoardMention.configure({
      suggestion: {
        char: "@",
        allowSpaces: true,
        items: ({ query }) => {
          const q = query.trim().toLowerCase();
          return props.people.filter((u) => u.displayName.toLowerCase().includes(q)).slice(0, MAX_SUGGESTIONS);
        },
        render: () => ({
          onStart: (p) => {
            suggest.index = 0;
            showSuggest(p);
          },
          onUpdate: showSuggest,
          onKeyDown: suggestKey,
          onExit: () => {
            suggest.open = false;
            suggest.pick = null;
          },
        }),
      },
    }),
  ],
  editorProps: {
    handleClick: openLinkOnClick,
    attributes: { class: "rich-text min-h-14 px-3 pt-2.5 pb-1 outline-none", "data-testid": props.testid },
    handleKeyDown: (_view, event) => {
      if (event.key === "Enter" && (event.ctrlKey || event.metaKey)) {
        if (editor.value) finishLinks(editor.value.view);
        emit("submit");
        return true;
      }
      if (event.key === "Escape" && listShown.value) {
        // The picker closes first (the suggestion plugin handles it); not on to the panel, which would close.
        event.stopPropagation();
        return false;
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
  onUpdate: ({ editor }) => emit("update:content", editor.isEmpty ? null : finishedHTML(editor)),
  onBlur: ({ editor }) => finishLinks(editor.view), // also on the way to the Post button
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
  { label: "Bold", icon: Bold, active: () => !!editor.value?.isActive("bold"), run: () => editor.value?.chain().focus().toggleBold().run() },
  { label: "Italic", icon: Italic, active: () => !!editor.value?.isActive("italic"), run: () => editor.value?.chain().focus().toggleItalic().run() },
  { label: "Code", icon: Code, active: () => !!editor.value?.isActive("code"), run: () => editor.value?.chain().focus().toggleCode().run() },
  { label: "Bulleted list", icon: List, active: () => !!editor.value?.isActive("bulletList"), run: () => editor.value?.chain().focus().toggleBulletList().run() },
  { label: "Numbered list", icon: ListOrdered, active: () => !!editor.value?.isActive("orderedList"), run: () => editor.value?.chain().focus().toggleOrderedList().run() },
  { label: "Link", icon: LinkIcon, active: () => !!editor.value?.isActive("link"), run: openLink },
];
</script>

<template>
  <div
    ref="root"
    class="relative rounded-xl border border-input bg-card shadow-card transition-[border-color,box-shadow] focus-within:border-ring/70 focus-within:ring-3 focus-within:ring-ring/20"
  >
    <EditorContent :editor="editor" />
    <ul
      v-if="listShown"
      class="absolute z-50 w-56 overflow-hidden rounded-lg border bg-popover p-1 text-sm text-popover-foreground shadow-lift"
      :style="{ left: `${suggest.left}px`, top: `${suggest.top}px` }"
      role="listbox"
      aria-label="Mention someone"
      data-testid="mention-list"
    >
      <li v-if="!suggest.items.length" class="px-2 py-1.5 text-muted-foreground">Nobody on this board by that name</li>
      <li
        v-for="(user, i) in suggest.items"
        :key="user.id"
        role="option"
        :aria-selected="i === suggest.index"
        :class="['cursor-default truncate rounded-sm px-2 py-1.5', i === suggest.index && 'bg-accent text-accent-foreground']"
        :data-testid="`mention-option-${user.displayName}`"
        @mousedown.prevent="suggest.pick?.(user)"
        @mouseenter="suggest.index = i"
      >
        {{ user.displayName }}
      </li>
    </ul>
    <form v-if="linkOpen" class="mx-2 flex items-center gap-2 border-t py-2" @submit.prevent="applyLink">
      <Input ref="linkInput" v-model="linkHref" type="text" inputmode="url" placeholder="https://…" class="h-8" aria-label="Link address" @keydown.esc.prevent.stop="linkOpen = false" />
      <Button type="submit" size="sm">Apply</Button>
      <Button v-if="editor?.isActive('link')" type="button" variant="ghost" size="icon" class="size-8" aria-label="Remove link" @click="removeLink">
        <Unlink class="size-4" />
      </Button>
    </form>
    <div v-if="editor" class="flex flex-wrap items-center gap-0.5 px-1.5 pt-0.5 pb-1.5" role="toolbar" aria-label="Formatting">
      <Button
        v-for="a in actions"
        :key="a.label"
        type="button"
        variant="ghost"
        size="icon"
        class="size-8 text-muted-foreground hover:text-foreground"
        :class="{ 'bg-highlight/60 text-highlight-foreground hover:bg-highlight/70 hover:text-highlight-foreground dark:bg-highlight/15 dark:text-highlight': a.active() }"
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
