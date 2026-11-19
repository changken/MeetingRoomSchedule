<script setup lang="ts">
import { ref } from 'vue'
import DemoAccountButtons from '../components/DemoAccountButtons.vue'
import { useSignIn } from '../composables/useSignIn'
import { useSessionStore } from '../stores/session'

const session = useSessionStore()
const signIn = useSignIn()
const email = ref('')
const password = ref('')
</script>

<template>
  <main>
    <h1>會議室預約系統</h1>
    <form @submit.prevent="signIn(email, password)">
      <label>Email <input v-model="email" type="email" required autocomplete="username" /></label>
      <label>密碼 <input v-model="password" type="password" required autocomplete="current-password" /></label>
      <button type="submit">登入</button>
    </form>
    <p v-if="session.error" role="alert" class="error">{{ session.error }}</p>
    <DemoAccountButtons />
  </main>
</template>
