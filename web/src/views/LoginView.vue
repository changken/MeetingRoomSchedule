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
  <main class="container py-5" style="max-width: 28rem">
    <h1 class="h3 mb-4">會議室預約系統</h1>
    <form class="vstack gap-3" @submit.prevent="signIn(email, password)">
      <label class="form-label mb-0">
        Email
        <input v-model="email" class="form-control" type="email" required autocomplete="username" />
      </label>
      <label class="form-label mb-0">
        密碼
        <input v-model="password" class="form-control" type="password" required autocomplete="current-password" />
      </label>
      <button type="submit" class="btn btn-primary">登入</button>
    </form>
    <div v-if="session.error" role="alert" class="alert alert-danger mt-3">{{ session.error }}</div>
    <DemoAccountButtons />
  </main>
</template>
