<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, useAttrs } from "vue";
import { Eye, EyeOff } from "@lucide/vue";
import { Input } from "@/components/ui/input";

// id, autocomplete, aria-invalid and data-testid belong on the input itself (labels, password
// managers and tests find it there); only class (width, margins) goes on the wrapper, so the eye
// stays inside the field.
defineOptions({ inheritAttrs: false });

const model = defineModel<string>({ default: "" });
const visible = ref(false);
const attrs = useAttrs();
const inputAttrs = computed(() => {
  const { class: _class, ...rest } = attrs;
  return rest;
});

// Hidden again once the form is sent, so a failed attempt doesn't leave it on screen.
const wrapper = ref<HTMLElement | null>(null);
let form: HTMLFormElement | null = null;
const hide = () => (visible.value = false);
onMounted(() => {
  form = wrapper.value?.closest("form") ?? null;
  form?.addEventListener("submit", hide);
});
onBeforeUnmount(() => form?.removeEventListener("submit", hide));
</script>

<template>
  <div ref="wrapper" class="relative" :class="attrs.class">
    <!-- ::-ms-reveal: Edge draws its own eye in password fields; one is enough. -->
    <Input
      v-bind="inputAttrs"
      v-model="model"
      :type="visible ? 'text' : 'password'"
      class="pr-10 [&::-ms-reveal]:hidden"
    />
    <!-- type="button": Enter in the field still submits the form. mousedown.prevent keeps focus
         (and a phone's keyboard) in the field. A fixed label with aria-pressed: "Show password,
         pressed" means it is shown. -->
    <button
      type="button"
      class="absolute inset-y-0 right-0 flex w-10 items-center justify-center rounded-r-md text-muted-foreground outline-none hover:text-foreground focus-visible:ring-3 focus-visible:ring-ring/80"
      aria-label="Show password"
      :aria-pressed="visible"
      :title="visible ? 'Hide password' : 'Show password'"
      data-testid="password-toggle"
      @mousedown.prevent
      @click="visible = !visible"
    >
      <EyeOff v-if="visible" class="size-4" aria-hidden="true" />
      <Eye v-else class="size-4" aria-hidden="true" />
    </button>
  </div>
</template>
