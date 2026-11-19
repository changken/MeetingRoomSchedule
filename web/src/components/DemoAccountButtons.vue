<script setup lang="ts">
import { useSignIn } from '../composables/useSignIn'
import { demoAccounts } from '../demo/accounts'

const signIn = useSignIn()
</script>

<template>
  <section class="demo">
    <h2>示範用帳號</h2>
    <p>這些是公開的示範用帳號，任何人都能登入。</p>
    <ul class="demo-accounts">
      <li v-for="account in demoAccounts" :key="account.email">
        <button type="button" data-testid="demo-login" @click="signIn(account.email, account.password)">
          {{ account.label }}
        </button>
        <span>密碼：<code>{{ account.password }}</code></span>
      </li>
    </ul>
  </section>
</template>
