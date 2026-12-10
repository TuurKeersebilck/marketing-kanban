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
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { useApiCall } from "@/composables/useApiCall";
import { useAppToast } from "@/composables/useAppToast";
import { inviteService, type InviteResult } from "@/services/invites";
import type { BoardRole } from "@/services/users";

const props = defineProps<{ boardId: string; boardName: string }>();
const emit = defineEmits<{ added: [result: InviteResult] }>();
const open = defineModel<boolean>("open", { required: true });

const toast = useAppToast();
const email = ref("");
const role = ref<BoardRole>("Member");
const touched = ref(false);

watch(open, (isOpen) => {
  if (isOpen) {
    email.value = "";
    role.value = "Member";
    touched.value = false;
    error.value = null;
  }
});

const { execute: invite, loading, error } = useApiCall((e: string, r: BoardRole) => inviteService.inviteToBoard(props.boardId, e, r));

const emailError = computed(() => {
  if (!touched.value) return null;
  const value = email.value.trim();
  if (!value) return "Enter an email address.";
  if (!/^[^\s@]+@[^\s@]+$/.test(value)) return "Enter a valid email address.";
  return error.value?.fieldErrors.email?.[0] ?? null;
});
/** ALREADY_MEMBER and anything else without field errors. */
const formError = computed(() =>
  error.value && Object.keys(error.value.fieldErrors).length === 0 ? error.value.message : null,
);

async function submit() {
  touched.value = true;
  error.value = null;
  if (emailError.value || loading.value) return;
  const result = await invite(email.value.trim(), role.value);
  if (!result) return;
  toast.success(
    result.outcome === "AddedToBoard"
      ? `${result.email} was added to ${props.boardName}`
      : `Invitation sent to ${result.email}`,
  );
  emit("added", result);
  open.value = false;
}
</script>

<template>
  <Dialog v-model:open="open">
    <DialogContent class="sm:max-w-md">
      <DialogHeader>
        <DialogTitle>Add someone to {{ boardName }}</DialogTitle>
        <DialogDescription>
          Use their exact email address. If they already have an account they are added right away, otherwise they get
          an invitation.
        </DialogDescription>
      </DialogHeader>

      <form class="flex flex-col gap-4" novalidate @submit.prevent="submit">
        <p
          v-if="formError"
          role="alert"
          data-testid="add-member-error"
          class="rounded-md border border-destructive/30 bg-destructive/10 px-3 py-2 text-sm text-destructive"
        >
          {{ formError }}
        </p>
        <div class="flex flex-col gap-1.5">
          <Label for="member-email">Email</Label>
          <Input
            id="member-email"
            v-model="email"
            type="email"
            autocomplete="off"
            placeholder="name@company.com"
            :aria-invalid="!!emailError"
            data-testid="add-member-email"
          />
          <p v-if="emailError" class="text-xs text-destructive">{{ emailError }}</p>
        </div>
        <div class="flex flex-col gap-1.5">
          <Label for="member-role">Role</Label>
          <Select v-model="role">
            <SelectTrigger id="member-role" class="w-full" data-testid="add-member-role">
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              <SelectItem value="Member">Board Member: works on tickets</SelectItem>
              <SelectItem value="Admin">Board Admin: also settings and members</SelectItem>
            </SelectContent>
          </Select>
        </div>

        <DialogFooter>
          <Button type="button" variant="outline" @click="open = false">Cancel</Button>
          <Button type="submit" :disabled="loading" data-testid="add-member-submit">
            <Loader2 v-if="loading" class="size-4 animate-spin" />
            Add
          </Button>
        </DialogFooter>
      </form>
    </DialogContent>
  </Dialog>
</template>
