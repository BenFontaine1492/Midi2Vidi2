<script setup lang="ts">
// One setting: label on the left, control on the right and a short explanation below it.
defineProps<{ label: string; help?: string }>();
</script>

<template>
  <div class="setting">
    <span class="label">{{ label }}</span>
    <div class="control">
      <slot />
      <div v-if="help || $slots.help" class="help"><slot name="help">{{ help }}</slot></div>
    </div>
  </div>
</template>

<style scoped>
.setting {
  display: grid; grid-template-columns: 220px minmax(0, 1fr); gap: 16px; padding: 14px 0;
  border-bottom: 1px solid var(--m-line); align-items: start;
}
.label { font-size: 14px; padding-top: 8px; }
.control { min-width: 0; }
.help { color: var(--m-faint); font-size: 12px; margin-top: 6px; max-width: 560px; line-height: 1.5; }
</style>
