<script setup lang="ts">
import { useSignIn } from '../composables/useSignIn'
import { demoAccounts, demoPassword } from '../demo/accounts'

const signIn = useSignIn()
</script>

<template>
  <section class="demo">
    <h2>示範用帳號</h2>
    <p>這是公開的示範用密碼，任何人都能登入：<code>{{ demoPassword }}</code></p>
    <div class="demo-buttons">
      <button
        v-for="account in demoAccounts"
        :key="account.email"
        type="button"
        data-testid="demo-login"
        @click="signIn(account.email, demoPassword)"
      >
        {{ account.label }}
      </button>
    </div>
  </section>
</template>
