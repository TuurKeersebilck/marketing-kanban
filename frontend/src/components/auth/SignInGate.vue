<script setup lang="ts">
import { useWorkspaceStore } from "@/stores/workspace";
import LoadingState from "@/components/common/LoadingState.vue";
import ErrorState from "@/components/common/ErrorState.vue";
import { Button } from "@/components/ui/button";

/** Waits until the server has said whether Google is there next to passwords (#200, #214), so the page doesn't jump.
 *  A page that is only about Google (an old bookmark or email) says where to go when it isn't. */
defineProps<{ googleOnly?: boolean }>();
const workspace = useWorkspaceStore();
</script>

<template>
  <div v-if="workspace.googleSignIn === false && googleOnly" class="flex flex-col gap-5" data-testid="google-off">
    <p class="text-sm text-muted-foreground">Signing in with Google isn't set up here. Use your email address and password.</p>
    <Button variant="outline" size="lg" as-child><RouterLink to="/login">Go to sign in</RouterLink></Button>
  </div>
  <slot v-else-if="workspace.googleSignIn !== null" />
  <ErrorState v-else-if="workspace.infoFailed" message="The app can't be reached right now." @retry="workspace.loadInfo()" />
  <LoadingState v-else />
</template>
