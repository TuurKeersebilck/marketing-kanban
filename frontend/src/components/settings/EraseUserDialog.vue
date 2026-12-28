<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { Loader2 } from "@lucide/vue";
import {
  AlertDialog,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
} from "@/components/ui/alert-dialog";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { useApiCall } from "@/composables/useApiCall";
import { userService, type WorkspaceUser } from "@/services/users";

/** Erasing the personal data of someone who left (#240): what goes, what stays, and their name typed to confirm. */
const props = defineProps<{ user: WorkspaceUser | null }>();
const open = defineModel<boolean>("open", { required: true });
const emit = defineEmits<{
  erased: [user: WorkspaceUser];
  /** Refused because the list is out of date: enabled again, or erased by someone else. */
  stale: [];
}>();

const typedName = ref("");
/** As people read it: a name can have two spaces in it, which the page shows as one. */
const plain = (name: string) => name.replace(/\s+/g, " ").trim();
const nameMatches = computed(() => !!props.user && plain(typedName.value) === plain(props.user.displayName));

const { execute, loading: erasing, error } = useApiCall(async (id: string) => {
  await userService.erase(id);
  return true;
});

watch(open, (isOpen) => {
  if (!isOpen) return;
  typedName.value = "";
  error.value = null;
});

async function onErase() {
  const user = props.user;
  if (!user || !nameMatches.value || erasing.value) return;
  if (await execute(user.id)) {
    open.value = false;
    emit("erased", user);
  } else if (["USER_NOT_FOUND", "USER_NOT_DISABLED"].includes(error.value?.code ?? "")) {
    emit("stale");
  }
}
</script>

<template>
  <!-- Not closable while it runs (Escape included): the result, or the error, shows in it. -->
  <AlertDialog :open="open" @update:open="(value: boolean) => erasing || (open = value)">
    <AlertDialogContent class="max-h-[calc(100dvh-2rem)] overflow-y-auto" data-testid="erase-dialog">
      <AlertDialogHeader>
        <AlertDialogTitle>Erase the personal data of {{ user?.displayName }}?</AlertDialogTitle>
        <AlertDialogDescription>
          For someone who left and wants to be removed. This can't be undone, and the account can't be enabled again.
        </AlertDialogDescription>
      </AlertDialogHeader>
      <div class="flex flex-col gap-4 text-sm">
        <div>
          <h4 class="font-semibold">What goes</h4>
          <ul class="mt-1.5 list-disc space-y-1 pl-5 text-muted-foreground">
            <li>Their name: it becomes “Deleted user”, also in mentions and in the history</li>
            <li>Their email address, picture, way to sign in, notifications and settings</li>
            <li>Their place on boards: they are taken off their tickets as assignee</li>
          </ul>
        </div>
        <div>
          <h4 class="font-semibold">What stays</h4>
          <ul class="mt-1.5 list-disc space-y-1 pl-5 text-muted-foreground">
            <li>Tickets, comments and files they made, under “Deleted user”</li>
            <li>What people typed themselves, such as a name in a description or in a file</li>
            <li>Backups from before today, until you throw them away</li>
          </ul>
        </div>
      </div>
      <form class="grid gap-2" @submit.prevent="onErase">
        <Label for="erase-user-name" class="block leading-normal wrap-anywhere">Type <span class="font-semibold text-foreground">{{ user?.displayName }}</span> to confirm</Label>
        <Input id="erase-user-name" v-model="typedName" autocomplete="off" spellcheck="false" data-testid="erase-user-name" />
        <p v-if="error" role="alert" class="text-sm text-destructive">{{ error.message }}</p>
      </form>
      <AlertDialogFooter>
        <AlertDialogCancel :disabled="erasing">Cancel</AlertDialogCancel>
        <!-- A plain button, not AlertDialogAction: the dialog stays open while it runs and when it fails. -->
        <Button variant="destructive" :disabled="!nameMatches || erasing" data-testid="confirm-erase" @click="onErase">
          <Loader2 v-if="erasing" class="size-4 animate-spin" /> Erase personal data
        </Button>
      </AlertDialogFooter>
    </AlertDialogContent>
  </AlertDialog>
</template>
