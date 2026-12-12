import { createVuetify } from 'vuetify';
import { aliases, mdi } from 'vuetify/iconsets/mdi-svg';

/** "Studio console": graphite surfaces, one amber accent, IBM Plex type (see styles.css). */
export const vuetify = createVuetify({
  icons: { defaultSet: 'mdi', aliases, sets: { mdi } },
  theme: {
    defaultTheme: 'studio',
    themes: {
      studio: {
        dark: true,
        colors: {
          background: '#111214',
          surface: '#16171a',
          'surface-bright': '#1f2024',
          'surface-light': '#1f2024',
          'surface-variant': '#2a2c31',
          'on-surface-variant': '#e6e6e3',
          primary: '#f2a93b',
          'on-primary': '#1a1306',
          secondary: '#5fb3f9',
          'on-secondary': '#06131f',
          error: '#ff8a73',
          warning: '#f2a93b',
          success: '#8fd18b',
          info: '#5fb3f9',
          'on-background': '#e6e6e3',
          'on-surface': '#e6e6e3',
        },
        variables: {
          'border-color': '#34363c',
          'border-opacity': 1,
          'high-emphasis-opacity': 0.95,
          'medium-emphasis-opacity': 0.7,
        },
      },
    },
  },
  defaults: {
    VTextField: { variant: 'outlined', density: 'compact', hideDetails: 'auto', color: 'primary' },
    VSelect: { variant: 'outlined', density: 'compact', hideDetails: 'auto', color: 'primary' },
    VAutocomplete: { variant: 'outlined', density: 'compact', hideDetails: 'auto', color: 'primary' },
    VCombobox: { variant: 'outlined', density: 'compact', hideDetails: 'auto', color: 'primary' },
    VTextarea: { variant: 'outlined', density: 'compact', hideDetails: 'auto', color: 'primary' },
    VCheckbox: { density: 'compact', hideDetails: true, color: 'primary' },
    VSwitch: { density: 'compact', hideDetails: true, color: 'primary', inset: true },
    VSlider: { density: 'compact', hideDetails: true, color: 'primary', thumbSize: 14, trackSize: 3 },
    VBtn: { variant: 'outlined', rounded: 'sm', class: 'text-none' },
    VBtnToggle: { density: 'compact', variant: 'outlined', divided: true },
    VTooltip: { location: 'top', maxWidth: 360, openDelay: 250 },
    // The empty part of a bar takes its opacity from border-opacity (1 here), so give it its own dark colour.
    VProgressLinear: { color: 'primary', rounded: true, bgColor: '#2a2c31', bgOpacity: 1 },
  },
});
