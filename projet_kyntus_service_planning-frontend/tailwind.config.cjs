/* v178 — Nuanciers Kyntus Horizon (voir kyntus-horizon.css) */
const LAGON = { 50: '#f0fdfa', 100: '#ccfbf1', 200: '#99f6e4', 300: '#5eead4', 400: '#2dd4bf', 500: '#14b8a6', 600: '#0d9488', 700: '#0f766e', 800: '#115e59', 900: '#134e4a', 950: '#042f2e' };
const CORAIL = { 50: '#fef4f1', 100: '#fde6df', 200: '#fbcabd', 300: '#f8a690', 400: '#f5866b', 500: '#f2704f', 600: '#e0482a', 700: '#b93a20', 800: '#95311f', 900: '#7a2c1f', 950: '#42130b' };
const BLEU = { 50: '#eff4fb', 100: '#dde7f5', 200: '#bfd2ec', 300: '#95b4de', 400: '#6890cc', 500: '#4a7bc0', 600: '#3b6fb6', 700: '#315c97', 800: '#2b4c7b', 900: '#263f64', 950: '#192842' };
const VIOLET = { 50: '#f5f3ff', 100: '#ede9fe', 200: '#ddd6fe', 300: '#c4b5fd', 400: '#a78bfa', 500: '#8b5cf6', 600: '#7c3aed', 700: '#6d28d9', 800: '#5b21b6', 900: '#4c1d95', 950: '#2e1065' };

/** @type {import('tailwindcss').Config} */
module.exports = {
  darkMode: 'class',
  content: ['./src/**/*.{html,ts}'],
  theme: {
    extend: {
      colors: {
        /*
         * v68 — Les classes Tailwind « blue-* » suivent le bleu du logo Kyntus (#0D2E5B = blue-800),
         * décliné en nuancier de la même teinte : toute l'interface reste dans la couleur de marque.
         */
        blue: {
          50: '#eef3fa',
          100: '#dce6f4',
          200: '#b9cde8',
          300: '#9db9e2',
          400: '#6f95cf',
          500: '#3a68ab',
          600: '#22508f',
          700: '#163f76',
          800: '#0d2e5b',
          900: '#0a2347',
          950: '#061630',
        },
        /*
         * v178 — Couleurs d'accent alignées sur la palette Kyntus Horizon (lagon, corail, bleu, violet).
         * Les modules (Prime, Parrainage, Documentation…) utilisent ces classes Tailwind : une seule
         * source de vérité, sans toucher aux gabarits. Nuanciers à luminosité équivalente aux originaux.
         */
        emerald: LAGON,
        green: LAGON,
        teal: LAGON,
        cyan: LAGON,
        rose: CORAIL,
        red: CORAIL,
        indigo: BLEU,
        sky: BLEU,
        purple: VIOLET,
        brand: {
          DEFAULT: '#0d2e5b',
          50: '#eef3fa',
          100: '#dce6f4',
          200: '#b9cde8',
          300: '#9db9e2',
          400: '#6f95cf',
          500: '#3a68ab',
          600: '#22508f',
          700: '#163f76',
          800: '#0d2e5b',
          900: '#0a2347',
          950: '#061630',
        },
        navy: {
          950: 'rgb(var(--navy-950-rgb) / <alpha-value>)',
          900: 'rgb(var(--navy-900-rgb) / <alpha-value>)',
          800: 'rgb(var(--navy-800-rgb) / <alpha-value>)',
          700: 'rgb(var(--navy-700-rgb) / <alpha-value>)',
        },
        'electric-blue': 'rgb(var(--electric-blue-rgb) / <alpha-value>)',
        'soft-blue': 'rgb(var(--soft-blue-rgb) / <alpha-value>)',
        /* Tokens sémantiques (suivent theme-light / theme-dark via CSS vars) */
        surface: {
          1: 'var(--surface-1)',
          2: 'var(--surface-2)',
          3: 'var(--surface-3)',
        },
        ink: {
          1: 'var(--ink-1)',
          2: 'var(--ink-2)',
          3: 'var(--ink-3)',
        },
        line: {
          DEFAULT: 'var(--border-1)',
          soft: 'var(--border-2)',
        },
        accent: {
          DEFAULT: 'var(--accent)',
          hover: 'var(--accent-hover)',
        },
        success: 'var(--success)',
        warning: 'var(--warning)',
        danger: 'var(--danger)',
        info: 'var(--info)',
      },
      fontFamily: {
        sans: ['Inter', 'ui-sans-serif', 'system-ui', 'sans-serif'],
        display: ['Space Grotesk', 'Inter', 'ui-sans-serif', 'system-ui', 'sans-serif'],
      },
      transitionTimingFunction: {
        'out-expo': 'var(--ease-out)',
      },
      boxShadow: {
        'elevation-1': 'var(--shadow-1)',
        'elevation-2': 'var(--shadow-2)',
        'elevation-3': 'var(--shadow-3)',
      },
    },
  },
  plugins: [],
};
