<script setup lang="ts">
import { useRouter } from 'vue-router'
import DemoAccountButtons from '../components/DemoAccountButtons.vue'
import { useSessionStore } from '../stores/session'

const session = useSessionStore()
const router = useRouter()

async function signOut() {
  await session.signOut()
  await router.replace({ name: 'login' })
}
</script>

<template>
  <main>
    <h1>你不是員工</h1>
    <p>這個帳號沒有對應的員工，無法使用系統。請改用下面的示範用帳號，或登出。</p>
    <button type="button" data-testid="sign-out" @click="signOut">登出</button>
    <DemoAccountButtons />
  </main>
</template>
