<script setup lang="ts">
import { storeToRefs } from "pinia";
import { ref } from "vue";
import { useRoute } from "vue-router";
import { Archive, Bell, CalendarDays, CircleHelp, FileText, House, ListTodo, Laptop, LogOut, Moon, Plus, Settings, ShieldCheck, Sun, UserRound } from "@lucide/vue";
import {
  Sidebar,
  SidebarContent,
  SidebarFooter,
  SidebarGroup,
  SidebarGroupAction,
  SidebarGroupContent,
  SidebarGroupLabel,
  SidebarHeader,
  SidebarMenu,
  SidebarMenuButton,
  SidebarMenuItem,
  SidebarMenuSkeleton,
  SidebarRail,
} from "@/components/ui/sidebar";
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuLabel,
  DropdownMenuRadioGroup,
  DropdownMenuRadioItem,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu";
import UserAvatar from "@/components/common/UserAvatar.vue";
import { versionLabel } from "@/lib/version";
import BoardMark from "@/components/common/BoardMark.vue";
import WorkspaceLogo from "./WorkspaceLogo.vue";
import CreateBoardDialog from "@/components/boards/CreateBoardDialog.vue";
import { useWorkspaceStore } from "@/stores/workspace";
import { useAuthStore } from "@/stores/auth";
import { loginUrl } from "@/router/guards";
import { browser } from "@/lib/browser";
import { useTheme, type ThemePreference } from "@/composables/useTheme";

const workspace = useWorkspaceStore();
const { name, logoUrl, hasPrivacyNotice, hasTerms, boards, archivedBoards, boardsLoading, boardsLoaded } = storeToRefs(workspace);
const createOpen = ref(false);
const { preference, setTheme } = useTheme();
const route = useRoute();
const auth = useAuthStore();

/** Always ends on the login page, also when the logout request fails (the store is cleared anyway). */
async function signOut() {
  try {
    await auth.logout();
  } catch {
    // Signed out locally; the server session expires on its own.
  } finally {
    browser.assign(loginUrl());
  }
}

const onThemeChange = (value: unknown) => setTheme(value as ThemePreference);
</script>

<template>
  <Sidebar collapsible="icon" variant="inset">
    <SidebarHeader>
      <SidebarMenu>
        <SidebarMenuItem>
          <SidebarMenuButton size="lg" as-child>
            <RouterLink to="/">
              <WorkspaceLogo :name="name" :logo-url="logoUrl" />
              <span class="truncate font-display text-[0.9375rem] font-bold tracking-tight" data-testid="workspace-name">{{ name }}</span>
            </RouterLink>
          </SidebarMenuButton>
        </SidebarMenuItem>
      </SidebarMenu>
    </SidebarHeader>

    <SidebarContent>
      <SidebarGroup>
        <SidebarGroupContent>
          <SidebarMenu>
            <SidebarMenuItem>
              <SidebarMenuButton as-child tooltip="Home" :is-active="route.path === '/'">
                <RouterLink to="/" data-testid="home-link">
                  <House />
                  <span>Home</span>
                </RouterLink>
              </SidebarMenuButton>
            </SidebarMenuItem>
            <SidebarMenuItem>
              <SidebarMenuButton as-child tooltip="My tasks" :is-active="route.path === '/my-tasks'">
                <RouterLink to="/my-tasks" data-testid="my-tasks-link">
                  <ListTodo />
                  <span>My tasks</span>
                </RouterLink>
              </SidebarMenuButton>
            </SidebarMenuItem>
            <SidebarMenuItem>
              <SidebarMenuButton as-child tooltip="Calendar" :is-active="route.path === '/calendar'">
                <RouterLink to="/calendar" data-testid="calendar-link">
                  <CalendarDays />
                  <span>Calendar</span>
                </RouterLink>
              </SidebarMenuButton>
            </SidebarMenuItem>
          </SidebarMenu>
        </SidebarGroupContent>
      </SidebarGroup>
      <SidebarGroup>
        <SidebarGroupLabel>Boards</SidebarGroupLabel>
        <SidebarGroupAction
          v-if="auth.can('BoardCreate')"
          title="Create board"
          data-testid="create-board"
          @click="createOpen = true"
        >
          <Plus /> <span class="sr-only">Create board</span>
        </SidebarGroupAction>
        <SidebarGroupContent>
          <SidebarMenu>
            <template v-if="boardsLoading && !boardsLoaded">
              <SidebarMenuItem v-for="i in 3" :key="i">
                <SidebarMenuSkeleton />
              </SidebarMenuItem>
            </template>
            <SidebarMenuItem v-for="board in boards" v-else :key="board.id">
              <SidebarMenuButton as-child :tooltip="board.name" :is-active="route.params.prefix === board.prefix">
                <RouterLink :to="`/b/${board.prefix}`">
                  <BoardMark :prefix="board.prefix" class="-mx-0.5 size-5 rounded-[5px] text-[9px]" />
                  <span class="truncate">{{ board.name }}</span>
                </RouterLink>
              </SidebarMenuButton>
            </SidebarMenuItem>
            <SidebarMenuItem v-if="archivedBoards.length > 0">
              <SidebarMenuButton as-child tooltip="Archived boards" :is-active="route.path === '/boards/archived'" size="sm">
                <RouterLink to="/boards/archived" class="text-muted-foreground" data-testid="archived-boards-link">
                  <Archive />
                  <span>Archived ({{ archivedBoards.length }})</span>
                </RouterLink>
              </SidebarMenuButton>
            </SidebarMenuItem>
            <li
              v-if="(boardsLoaded || !boardsLoading) && boards.length === 0"
              class="text-muted-foreground px-2 py-1.5 text-xs group-data-[collapsible=icon]:hidden"
              data-testid="no-boards"
            >
              No boards yet
            </li>
          </SidebarMenu>
        </SidebarGroupContent>
      </SidebarGroup>
    </SidebarContent>

    <SidebarFooter>
      <SidebarMenu>
        <SidebarMenuItem>
          <SidebarMenuButton as-child tooltip="Help" :is-active="route.path.startsWith('/help')">
            <RouterLink to="/help" data-testid="help-link">
              <CircleHelp />
              <span>Help</span>
            </RouterLink>
          </SidebarMenuButton>
        </SidebarMenuItem>
        <SidebarMenuItem>
          <SidebarMenuButton as-child tooltip="Settings" :is-active="route.path.startsWith('/settings')">
            <RouterLink to="/settings">
              <Settings />
              <span>Settings</span>
            </RouterLink>
          </SidebarMenuButton>
        </SidebarMenuItem>
        <SidebarMenuItem>
          <DropdownMenu>
            <DropdownMenuTrigger as-child>
              <SidebarMenuButton size="lg" tooltip="Your profile" data-testid="profile-menu">
                <UserAvatar :name="auth.user?.displayName ?? ''" :url="auth.user?.avatarUrl" class="size-8 text-xs" aria-hidden="true" />
                <div class="grid min-w-0 text-left leading-tight">
                  <span class="truncate text-sm font-medium">{{ auth.user?.displayName ?? "Your profile" }}</span>
                  <span class="truncate text-xs text-muted-foreground">{{ auth.user?.email }}</span>
                </div>
              </SidebarMenuButton>
            </DropdownMenuTrigger>
            <DropdownMenuContent side="top" align="start" class="w-(--reka-dropdown-menu-trigger-width) min-w-56">
              <!-- Who is signed in: the trigger shows it too, but not in the collapsed (icon) sidebar. -->
              <div class="flex items-center gap-2.5 px-2 py-2">
                <UserAvatar :name="auth.user?.displayName ?? ''" :url="auth.user?.avatarUrl" class="size-8 text-xs" aria-hidden="true" />
                <div class="grid min-w-0 leading-tight">
                  <span class="truncate text-sm font-medium">{{ auth.user?.displayName }}</span>
                  <span class="truncate text-xs text-muted-foreground">{{ auth.user?.email }}</span>
                </div>
              </div>
              <DropdownMenuSeparator />
              <DropdownMenuLabel>Theme</DropdownMenuLabel>
              <DropdownMenuRadioGroup :model-value="preference" @update:model-value="onThemeChange">
                <DropdownMenuRadioItem value="light"><Sun class="size-4" /> Light</DropdownMenuRadioItem>
                <DropdownMenuRadioItem value="dark"><Moon class="size-4" /> Dark</DropdownMenuRadioItem>
                <DropdownMenuRadioItem value="system"><Laptop class="size-4" /> System</DropdownMenuRadioItem>
              </DropdownMenuRadioGroup>
              <DropdownMenuSeparator />
              <DropdownMenuItem as-child>
                <RouterLink to="/settings/account" data-testid="profile-account"><UserRound class="size-4" /> Profile</RouterLink>
              </DropdownMenuItem>
              <DropdownMenuItem as-child>
                <RouterLink to="/settings/notifications" data-testid="profile-notifications"><Bell class="size-4" /> Notifications</RouterLink>
              </DropdownMenuItem>
              <template v-if="hasPrivacyNotice || hasTerms">
                <DropdownMenuSeparator />
                <DropdownMenuItem v-if="hasPrivacyNotice" as-child>
                  <a href="/privacy" target="_blank" rel="noopener" data-testid="profile-privacy"><ShieldCheck class="size-4" /> Privacy notice</a>
                </DropdownMenuItem>
                <DropdownMenuItem v-if="hasTerms" as-child>
                  <a href="/terms" target="_blank" rel="noopener" data-testid="profile-terms"><FileText class="size-4" /> Terms of use</a>
                </DropdownMenuItem>
                <DropdownMenuSeparator />
              </template>
              <DropdownMenuItem data-testid="sign-out" @select="signOut"><LogOut class="size-4" /> Sign out</DropdownMenuItem>
              <DropdownMenuSeparator />
              <!-- Which version this installation runs (#167). -->
              <p class="px-2 py-1 text-xs text-muted-foreground tabular-nums" data-testid="app-version">Version {{ versionLabel }}</p>
            </DropdownMenuContent>
          </DropdownMenu>
        </SidebarMenuItem>
      </SidebarMenu>
    </SidebarFooter>
    <SidebarRail />
    <CreateBoardDialog v-model:open="createOpen" />
  </Sidebar>
</template>
