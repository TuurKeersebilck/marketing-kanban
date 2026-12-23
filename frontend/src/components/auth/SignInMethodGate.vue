<script setup lang="ts">
import { useWorkspaceStore } from "@/stores/workspace";
import LoadingState from "@/components/common/LoadingState.vue";
import ErrorState from "@/components/common/ErrorState.vue";
import { Button } from "@/components/ui/button";

/** Shows the slot of the way people sign in here (#200), once the server has said which: never the wrong form first. A page
 *  that only exists for the other way (an old bookmark or email) gives one slot, and says where to go instead. */
const workspace = useWorkspaceStore();
</script>

<template>
  <slot v-if="workspace.signInMethod" :name="workspace.signInMethod === 'Google' ? 'google' : 'password'">
    <div class="flex flex-col gap-5" data-testid="other-method">
      <p class="text-sm text-muted-foreground">
        {{ workspace.signInMethod === "Google" ? "This workspace signs in with Google, not with a password." : "This workspace signs in with a password, not with Google." }}
      </p>
      <Button variant="outline" size="lg" as-child><RouterLink to="/login">Go to sign in</RouterLink></Button>
    </div>
  </slot>
  <ErrorState v-else-if="workspace.infoFailed" message="The app can't be reached right now." @retry="workspace.loadInfo()" />
  <LoadingState v-else />
</template>
