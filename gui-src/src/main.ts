import { createApp } from 'vue';
import '@fontsource/ibm-plex-sans/400.css';
import '@fontsource/ibm-plex-sans/500.css';
import '@fontsource/ibm-plex-sans/600.css';
import '@fontsource/ibm-plex-mono/400.css';
import '@fontsource/ibm-plex-mono/500.css';
import 'vuetify/styles';
import './styles.css';
import App from './App.vue';
import { vuetify } from './vuetify';

createApp(App).use(vuetify).mount('#app');
