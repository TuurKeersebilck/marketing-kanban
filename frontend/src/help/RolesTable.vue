<script setup lang="ts">
import { Check, Minus } from "@lucide/vue";
import roles from "./roles.json";

/** The role table (#65), from roles.json; a backend test checks it against RolePermissions. */
const columns = [
  { key: "workspaceAdmin", label: "Workspace Admin" },
  { key: "boardAdmin", label: "Board Admin" },
  { key: "boardMember", label: "Board Member" },
  { key: "archivedBoard", label: "On an archived board" },
] as const;
</script>

<template>
  <div class="overflow-x-auto rounded-xl border bg-card shadow-card">
    <table class="w-full min-w-[36rem] text-sm [overflow-wrap:normal]" data-testid="roles-table">
      <thead class="bg-muted/50 text-left">
        <tr>
          <th class="px-4 py-2.5 text-xs font-medium text-muted-foreground">What</th>
          <th v-for="c in columns" :key="c.key" class="px-3 py-2.5 text-center text-xs leading-tight font-medium text-muted-foreground">{{ c.label }}</th>
        </tr>
      </thead>
      <tbody>
        <tr v-for="row in roles.rows" :key="row.permission" class="border-t transition-colors hover:bg-muted/40" :data-permission="row.permission">
          <td class="px-4 py-2.5">{{ row.label }}</td>
          <td v-for="c in columns" :key="c.key" class="px-3 py-2.5 text-center">
            <template v-if="row[c.key] === null"><span class="text-xs text-muted-foreground">n/a</span></template>
            <Check v-else-if="row[c.key]" class="mx-auto size-4 text-foreground" aria-label="Yes" />
            <Minus v-else class="mx-auto size-4 text-muted-foreground" aria-label="No" />
          </td>
        </tr>
      </tbody>
    </table>
  </div>
</template>
