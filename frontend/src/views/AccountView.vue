<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { ImageUp, Loader2, Trash2 } from "@lucide/vue";
import SettingsLayout from "@/components/settings/SettingsLayout.vue";
import SettingsSection from "@/components/settings/SettingsSection.vue";
import UserAvatar from "@/components/common/UserAvatar.vue";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import PasswordInput from "@/components/auth/PasswordInput.vue";
import { Label } from "@/components/ui/label";
import { useApiCall } from "@/composables/useApiCall";
import { useAppToast } from "@/composables/useAppToast";
import { assistantsDisconnected, authService } from "@/services/auth";
import { AVATAR_SOURCE_MAX_BYTES, toAvatar } from "@/lib/avatarImage";
import { useAuthStore } from "@/stores/auth";
import { useWorkspaceStore } from "@/stores/workspace";

/** Settings → Your account → Profile (business-rules#Users and roles, #87): your own name, picture and password. */
const auth = useAuthStore();
const workspace = useWorkspaceStore();
// Loaded with the app; if that failed, the part about Google would stay away until a reload.
if (workspace.googleSignIn === null) void workspace.loadInfo();
const toast = useAppToast();

// Name: saves itself on blur or Enter, like the other settings fields.
const name = ref(auth.user?.displayName ?? "");
const { execute: saveNameCall, loading: savingName, error: nameSaveError } = useApiCall((n: string) => authService.updateMe(n));
const nameError = computed(() => {
  if (!name.value.trim()) return "Enter your name.";
  if (name.value.trim().length > 100) return "Use at most 100 characters.";
  return nameSaveError.value?.fieldErrors.displayName?.[0] ?? null;
});

// A server error belongs to the name that was sent: editing clears it, or the field could never save again.
watch(name, () => {
  if (nameSaveError.value) nameSaveError.value = null;
});

let saveNameAgain = false;
async function saveName() {
  const sent = name.value.trim();
  if (nameError.value || !auth.user || sent === auth.user.displayName) return;
  if (savingName.value) {
    saveNameAgain = true;
    return;
  }
  const me = await saveNameCall(sent);
  if (me) {
    auth.user = me;
    // Don't overwrite a name typed while this request was on its way.
    if (name.value.trim() === sent) name.value = me.displayName;
    toast.success("Name saved");
  } else if (nameSaveError.value && !nameSaveError.value.fieldErrors.displayName) {
    toast.error(nameSaveError.value.message);
  }
  if (saveNameAgain) {
    saveNameAgain = false;
    await saveName();
  }
}

// Picture (#139): any image the browser can open, cropped to its centre square and scaled down before upload.
const pictureInput = ref<HTMLInputElement>();
const preparing = ref(false);
const { execute: uploadPicture, loading: uploadingPicture } = useApiCall((b: Blob) => authService.uploadAvatar(b), { errorToast: true });
const { execute: removePictureCall, loading: removingPicture } = useApiCall(() => authService.removeAvatar(), { errorToast: true });
const pictureBusy = computed(() => preparing.value || uploadingPicture.value || removingPicture.value);

async function onPicture(event: Event) {
  const input = event.target as HTMLInputElement;
  const file = input.files?.[0];
  input.value = ""; // picking the same file again still fires
  if (!file || pictureBusy.value) return;
  if (!file.type.startsWith("image/")) return toast.error("Choose an image.");
  if (file.size > AVATAR_SOURCE_MAX_BYTES) return toast.error("The image can be at most 25 MB.");
  let picture: Blob;
  preparing.value = true;
  try {
    picture = await toAvatar(file);
  } catch {
    return toast.error("This image can't be opened. Try a PNG or JPEG.");
  } finally {
    preparing.value = false;
  }
  const me = await uploadPicture(picture);
  if (me) {
    auth.user = me;
    toast.success("Picture saved");
  }
}

async function removePicture() {
  const me = await removePictureCall();
  if (me) {
    auth.user = me;
    toast.success("Picture removed");
  }
}

// Password: a form with a button, because it needs the current one and a confirmation.
const current = ref("");
const next = ref("");
const confirm = ref("");
const touched = ref(false);
const { execute: changePasswordCall, loading: changing, error: passwordError } = useApiCall(
  (c: string, n: string) => authService.changePassword(c, n),
);
const currentError = computed(() =>
  (touched.value && !current.value ? "Enter your current password." : null) ?? passwordError.value?.fieldErrors.currentPassword?.[0] ?? null,
);
const nextError = computed(() =>
  (touched.value && next.value.length < 10 ? "Use at least 10 characters." : null) ?? passwordError.value?.fieldErrors.newPassword?.[0] ?? null,
);
const confirmError = computed(() => (touched.value && confirm.value !== next.value ? "The passwords don't match." : null));
const formError = computed(() =>
  passwordError.value && !passwordError.value.fieldErrors.currentPassword && !passwordError.value.fieldErrors.newPassword
    ? passwordError.value.message
    : null,
);

async function changePassword() {
  touched.value = true;
  passwordError.value = null;
  if (currentError.value || nextError.value || confirmError.value || changing.value) return;
  const changed = await changePasswordCall(current.value, next.value);
  if (passwordError.value || !changed) return;
  current.value = next.value = confirm.value = "";
  touched.value = false;
  const assistants = assistantsDisconnected(changed.disconnectedAssistants);
  toast.success("Password changed. Other devices were signed out.", assistants || undefined);
}

// Changing how you sign in (#214) goes through your mailbox, like on the sign-in page.
const { execute: requestLink, loading: sendingLink, error: linkError } = useApiCall(
  (to: "google" | "password") => (to === "google" ? authService.connectLink : authService.forgotPassword)(auth.user!.email),
  { errorToast: true },
);
const linkSent = ref(false);
async function sendLink(to: "google" | "password") {
  if (sendingLink.value) return;
  await requestLink(to);
  linkSent.value = !linkError.value;
}
</script>

<template>
  <SettingsLayout data-testid="account">
    <SettingsSection
      title="Profile"
      description="Your name and picture are shown on tickets and comments, your name also in emails to others."
      data-testid="account-profile"
    >
      <div class="flex flex-col gap-6">
        <div class="flex flex-col gap-1.5">
          <span class="text-sm font-medium">Picture</span>
          <div class="flex flex-wrap items-center gap-3">
            <UserAvatar :name="auth.user?.displayName ?? ''" :url="auth.user?.avatarUrl" class="size-14 text-base" />
            <input
              ref="pictureInput"
              type="file"
              accept="image/*"
              class="hidden"
              data-testid="account-picture-input"
              @change="onPicture"
            />
            <Button variant="outline" size="sm" :disabled="pictureBusy" data-testid="account-picture-upload" @click="pictureInput?.click()">
              <Loader2 v-if="preparing || uploadingPicture" class="size-4 animate-spin" />
              <ImageUp v-else class="size-4" />
              {{ auth.user?.avatarUrl ? "Change picture" : "Add picture" }}
            </Button>
            <Button
              v-if="auth.user?.avatarUrl"
              variant="ghost"
              size="sm"
              :disabled="pictureBusy"
              data-testid="account-picture-remove"
              @click="removePicture"
            >
              <Loader2 v-if="removingPicture" class="size-4 animate-spin" />
              <Trash2 v-else class="size-4" />
              Remove
            </Button>
          </div>
          <p class="text-xs text-muted-foreground">The middle square of the image is used. Without a picture, your initials are shown.</p>
        </div>
        <div class="flex flex-col gap-1.5">
          <Label for="account-name">Name</Label>
          <div class="flex items-center gap-2">
            <Input
              id="account-name"
              v-model="name"
              maxlength="100"
              autocomplete="name"
              class="sm:w-80"
              :aria-invalid="!!nameError"
              data-testid="account-name"
              @blur="saveName"
              @keydown.enter.prevent="saveName"
            />
            <Loader2 v-if="savingName" class="size-4 animate-spin text-muted-foreground" />
          </div>
          <p v-if="nameError" class="text-xs text-destructive">{{ nameError }}</p>
        </div>
        <div class="flex flex-col gap-1.5">
          <Label for="account-email">Email</Label>
          <Input id="account-email" :model-value="auth.user?.email" disabled class="sm:w-80" />
          <p class="text-xs text-muted-foreground">You sign in with this address. It can't be changed in the app.</p>
        </div>
      </div>
    </SettingsSection>

    <SettingsSection
      v-if="auth.user?.hasPassword"
      title="Password"
      description="Changing it signs you out on every other device."
      data-testid="account-password"
    >
      <form class="flex flex-col gap-4 sm:w-80" novalidate @submit.prevent="changePassword">
        <div v-if="formError" role="alert" class="rounded-md border border-destructive/30 bg-destructive/10 px-3 py-2 text-sm text-destructive">
          {{ formError }}
        </div>
        <!-- For password managers: which account this form belongs to. -->
        <input type="email" :value="auth.user?.email" autocomplete="username" class="sr-only" tabindex="-1" aria-hidden="true" readonly />
        <div class="flex flex-col gap-1.5">
          <Label for="account-current">Current password</Label>
          <PasswordInput id="account-current" v-model="current" autocomplete="current-password" :aria-invalid="!!currentError" data-testid="account-current" />
          <p v-if="currentError" class="text-xs text-destructive">{{ currentError }}</p>
        </div>
        <div class="flex flex-col gap-1.5">
          <Label for="account-new">New password</Label>
          <PasswordInput id="account-new" v-model="next" autocomplete="new-password" :aria-invalid="!!nextError" data-testid="account-new" />
          <p v-if="nextError" class="text-xs text-destructive">{{ nextError }}</p>
          <p v-else class="text-xs text-muted-foreground">At least 10 characters. A few words in a row work well.</p>
        </div>
        <div class="flex flex-col gap-1.5">
          <Label for="account-confirm">Repeat new password</Label>
          <PasswordInput id="account-confirm" v-model="confirm" autocomplete="new-password" :aria-invalid="!!confirmError" data-testid="account-confirm" />
          <p v-if="confirmError" class="text-xs text-destructive">{{ confirmError }}</p>
        </div>
        <Button type="submit" class="self-start" :disabled="changing" data-testid="account-change-password">
          <Loader2 v-if="changing" class="size-4 animate-spin" />
          Change password
        </Button>
      </form>
    </SettingsSection>

    <SettingsSection
      v-if="auth.user && (workspace.googleSignIn || !auth.user.hasPassword)"
      :title="auth.user.hasPassword ? 'Google' : 'Signing in'"
      :description="auth.user.hasPassword ? 'You can sign in with Google instead of a password.' : 'You sign in with Google, so there is no password here.'"
      data-testid="account-google"
    >
      <div class="flex flex-col items-start gap-3">
        <p class="max-w-prose text-sm text-muted-foreground">
          {{
            auth.user.hasPassword
              ? "We email you a link to connect the Google account with this address. It replaces your password."
              : `We email you a link${workspace.googleSignIn ? " to connect another Google account with this address, or" : ""} to use a password instead.`
          }}
          Using it signs you out on every other device and disconnects your AI assistants.
        </p>
        <p v-if="linkSent" class="text-sm" role="status" data-testid="account-link-sent">
          A link is on its way to {{ auth.user.email }}. It works for one hour.
        </p>
        <div v-else class="flex flex-wrap gap-2">
          <Button v-if="workspace.googleSignIn" variant="outline" :disabled="sendingLink" data-testid="account-connect-google" @click="sendLink('google')">
            {{ auth.user.hasPassword ? "Connect Google" : "Connect another Google account" }}
          </Button>
          <Button v-if="!auth.user.hasPassword" variant="outline" :disabled="sendingLink" data-testid="account-use-password" @click="sendLink('password')">Use a password</Button>
        </div>
      </div>
    </SettingsSection>
  </SettingsLayout>
</template>
