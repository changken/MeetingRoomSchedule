<script setup lang="ts">
import { computed } from 'vue'
import { useRouter } from 'vue-router'
import { useSessionStore } from '../stores/session'

const session = useSessionStore()
const router = useRouter()
const roleLabel = computed(() => (session.me?.role === 'admin' ? '管理員' : '員工'))

async function signOut() {
  await session.signOut()
  await router.replace({ name: 'login' })
}
</script>

<template>
  <nav class="navbar bg-body-tertiary border-bottom">
    <div class="container d-flex flex-wrap gap-2">
      <RouterLink class="navbar-brand mb-0" :to="{ name: 'room-search' }">會議室預約系統</RouterLink>
      <div class="d-flex align-items-center gap-2">
        <RouterLink class="btn btn-link btn-sm" :to="{ name: 'my-bookings' }" data-testid="nav-my-bookings">我的預約</RouterLink>
        <template v-if="session.me?.role === 'admin'">
          <RouterLink class="btn btn-link btn-sm" :to="{ name: 'admin-rooms' }" data-testid="nav-admin-rooms">會議室維護</RouterLink>
          <RouterLink class="btn btn-link btn-sm" :to="{ name: 'admin-equipment' }" data-testid="nav-admin-equipment">設備維護</RouterLink>
        </template>
        <span v-if="session.me" class="navbar-text py-0">
          {{ session.me.displayName }}
          <span class="badge text-bg-secondary">{{ roleLabel }}</span>
        </span>
        <button type="button" class="btn btn-outline-secondary btn-sm" data-testid="sign-out" @click="signOut">
          登出
        </button>
      </div>
    </div>
  </nav>
  <main class="container py-4">
    <slot />
  </main>
</template>
