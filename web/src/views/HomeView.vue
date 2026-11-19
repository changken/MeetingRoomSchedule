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
  <main>
    <h1>會議室預約系統</h1>
    <p v-if="session.me">
      {{ session.me.displayName }}（{{ roleLabel }}）
      <button type="button" data-testid="sign-out" @click="signOut">登出</button>
    </p>
  </main>
</template>
