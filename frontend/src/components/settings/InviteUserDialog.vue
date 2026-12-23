<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { Loader2 } from "@lucide/vue";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog";
import { useApiCall } from "@/composables/useApiCall";
import { useAppToast } from "@/composables/useAppToast";
import { inviteService } from "@/services/invites";
import { useWorkspaceStore } from "@/stores/workspace";

const open = defineModel<boolean>("open", { required: true });

const workspace = useWorkspaceStore();
const toast = useAppToast();
const email = ref("");
const touched = ref(false);

// Resets the form each time the dialog opens.
watch(open, (isOpen) => {
  if (isOpen) {
    email.value = "";
    touched.value = false;
    error.value = null;
  }
});

const { execute: invite, loading, error } = useApiCall((e: string) => inviteService.inviteToWorkspace(e));

const emailError = computed(() => {
  if (!touched.value) return null;
  const value = email.value.trim();
  if (!value) return "Enter an email address.";
  if (!/^[^\s@]+@[^\s@]+$/.test(value)) return "Enter a valid email address.";
  return error.value?.fieldErrors.email?.[0] ?? null;
});
/** USER_EXISTS and anything else without field errors. */
const formError = computed(() =>
  error.value && Object.keys(error.value.fieldErrors).length === 0 ? error.value.message : null,
);

async function submit() {
  touched.value = true;
  error.value = null;
  if (emailError.value || loading.value) return;
  const result = await invite(email.value.trim());
  if (!result) return;
  toast.success(`Invitation sent to ${result.email}`);
  open.value = false;
}
</script>

<template>
  <Dialog v-model:open="open">
    <DialogContent class="sm:max-w-md">
      <DialogHeader>
        <DialogTitle>Invite someone</DialogTitle>
        <DialogDescription>
          They get an email to {{ workspace.signInMethod === "Google" ? "sign in with the Google account of this address" : "choose a name and password" }}, and join as a Member without boards until someone adds them
          to one.
        </DialogDescription>
      </DialogHeader>

      <form class="flex flex-col gap-4" novalidate @submit.prevent="submit">
        <p
          v-if="formError"
          role="alert"
          data-testid="invite-error"
          class="rounded-md border border-destructive/30 bg-destructive/10 px-3 py-2 text-sm text-destructive"
        >
          {{ formError }}
        </p>
        <div class="flex flex-col gap-1.5">
          <Label for="invite-email">Email</Label>
          <Input
            id="invite-email"
            v-model="email"
            type="email"
            autocomplete="off"
            placeholder="name@company.com"
            :aria-invalid="!!emailError"
            data-testid="invite-email"
          />
          <p v-if="emailError" class="text-xs text-destructive">{{ emailError }}</p>
        </div>

        <DialogFooter>
          <Button type="button" variant="outline" @click="open = false">Cancel</Button>
          <Button type="submit" :disabled="loading" data-testid="invite-submit">
            <Loader2 v-if="loading" class="size-4 animate-spin" />
            Send invitation
          </Button>
        </DialogFooter>
      </form>
    </DialogContent>
  </Dialog>
</template>
