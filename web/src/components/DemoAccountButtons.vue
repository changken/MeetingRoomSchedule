<script setup lang="ts">
import { useSignIn } from '../composables/useSignIn'
import { demoAccounts } from '../demo/accounts'

const signIn = useSignIn()
</script>

<template>
  <section class="card mt-4">
    <div class="card-body">
      <h2 class="h5">示範用帳號</h2>
      <p class="text-body-secondary">這些是公開的示範用帳號，任何人都能登入。</p>
      <ul class="list-unstyled vstack gap-2 mb-0">
        <li v-for="account in demoAccounts" :key="account.email" class="d-flex flex-wrap align-items-center gap-2">
          <button
            type="button"
            class="btn btn-outline-primary btn-sm"
            data-testid="demo-login"
            @click="signIn(account.email, account.password)"
          >
            {{ account.label }}
          </button>
          <span>密碼：<code>{{ account.password }}</code></span>
        </li>
      </ul>
    </div>
  </section>
</template>
