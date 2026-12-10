<script setup lang="ts">
import { storeToRefs } from "pinia";
import { useRoute } from "vue-router";
import { KanbanSquare, Laptop, LogOut, Moon, Settings, Sun } from "@lucide/vue";
import {
  Sidebar,
  SidebarContent,
  SidebarFooter,
  SidebarGroup,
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
import { Avatar, AvatarFallback } from "@/components/ui/avatar";
import WorkspaceLogo from "./WorkspaceLogo.vue";
import { useWorkspaceStore } from "@/stores/workspace";
import { useTheme, type ThemePreference } from "@/composables/useTheme";

const workspace = useWorkspaceStore();
const { name, logoUrl, boards, boardsLoading } = storeToRefs(workspace);
const { preference, setTheme } = useTheme();
const route = useRoute();

const onThemeChange = (value: unknown) => setTheme(value as ThemePreference);
</script>

<template>
  <Sidebar collapsible="icon">
    <SidebarHeader>
      <SidebarMenu>
        <SidebarMenuItem>
          <SidebarMenuButton size="lg" as-child>
            <RouterLink to="/">
              <WorkspaceLogo :name="name" :logo-url="logoUrl" />
              <span class="truncate font-semibold" data-testid="workspace-name">{{ name }}</span>
            </RouterLink>
          </SidebarMenuButton>
        </SidebarMenuItem>
      </SidebarMenu>
    </SidebarHeader>

    <SidebarContent>
      <SidebarGroup>
        <SidebarGroupLabel>Boards</SidebarGroupLabel>
        <SidebarGroupContent>
          <SidebarMenu>
            <template v-if="boardsLoading">
              <SidebarMenuItem v-for="i in 3" :key="i">
                <SidebarMenuSkeleton />
              </SidebarMenuItem>
            </template>
            <SidebarMenuItem v-for="board in boards" v-else :key="board.id">
              <SidebarMenuButton as-child :tooltip="board.name" :is-active="route.params.prefix === board.prefix">
                <RouterLink :to="`/b/${board.prefix}`">
                  <KanbanSquare />
                  <span class="truncate">{{ board.name }}</span>
                </RouterLink>
              </SidebarMenuButton>
            </SidebarMenuItem>
            <li
              v-if="!boardsLoading && boards.length === 0"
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
                <Avatar class="size-8 rounded-md">
                  <AvatarFallback class="rounded-md text-xs">?</AvatarFallback>
                </Avatar>
                <span class="truncate text-sm">Your profile</span>
              </SidebarMenuButton>
            </DropdownMenuTrigger>
            <DropdownMenuContent side="top" align="start" class="w-56">
              <DropdownMenuLabel>Theme</DropdownMenuLabel>
              <DropdownMenuRadioGroup :model-value="preference" @update:model-value="onThemeChange">
                <DropdownMenuRadioItem value="light"><Sun class="size-4" /> Light</DropdownMenuRadioItem>
                <DropdownMenuRadioItem value="dark"><Moon class="size-4" /> Dark</DropdownMenuRadioItem>
                <DropdownMenuRadioItem value="system"><Laptop class="size-4" /> System</DropdownMenuRadioItem>
              </DropdownMenuRadioGroup>
              <DropdownMenuSeparator />
              <!-- Sign out arrives with authentication (#7). -->
              <DropdownMenuItem disabled><LogOut class="size-4" /> Sign out</DropdownMenuItem>
            </DropdownMenuContent>
          </DropdownMenu>
        </SidebarMenuItem>
      </SidebarMenu>
    </SidebarFooter>
    <SidebarRail />
  </Sidebar>
</template>
