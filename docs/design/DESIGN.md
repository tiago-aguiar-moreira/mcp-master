---
version: "alpha"
name: "Estilo Fluent AI"
description: "Estilo Fluent AI — Design tech-inspired com ai, productivity, cloud. Template e prompt pronto para IA."
colors:
  primary: "#0078D4"
  secondary: "#FFFFFF"
  tertiary: "#2F2F2F"
  neutral: "#F2F2F2"
  surface: "#008080"
  accent: "#107C10"
typography:
  h1:
    fontFamily: Segoe UI
    fontSize: 2.5rem
    fontWeight: 700
  body-md:
    fontFamily: Segoe UI
    fontSize: 1rem
    fontWeight: 400
rounded:
  sm: 4px
  md: 8px
  lg: 12px
components:
  button-primary:
    backgroundColor: "{colors.primary}"
    textColor: "{colors.neutral}"
    rounded: "{rounded.sm}"
    padding: 12px
---

## Overview

Estilo Fluent AI — Design tech-inspired com ai, productivity, cloud. Template e prompt pronto para IA. Estilo Estilo Fluent AI representa uma tendência moderna em design UI/UX web com foco em tech-inspired.

- Density: 3/10 — Airy
- Variance: 3/10 — Restrained
- Motion: 4/10 — Subtle

- **Style:** Clean, Professional, Adaptive
- **Keywords:** AI, productivity, cloud, enterprise, intelligent, adaptive, clean, professional, modern, integrated
- **Era:** 2026+ AI-Powered Productivity
- **Light/Dark:** ✓ Full / ✓ Full (com alternância de tema)

## Colors

- **Azul Corporativo** (#0078D4) — Accent highlight, links and focus states
- **Branco** (#FFFFFF) — Light surface, card backgrounds
- **Cinza Escuro** (#2F2F2F) — Dark surface, primary background
- **Cinza Claro** (#F2F2F2) — Secondary text, borders, muted elements
- **Verde-azulado** (#008080) — Success states, positive indicators
- **Verde** (#107C10) — Success states, positive indicators
- **Roxo** (#5C2D91) — Accent color, emphasis elements
- **Laranja** (#FF8C00) — Warm accent, call-to-action secondary

## Typography

- **Display / Hero:** Segoe UI — Weight 700, tight tracking, used for headline impact
- **Body:** Segoe UI — Weight 400, 16px/1.6 line-height, max 72ch per line
- **UI Labels / Captions:** Segoe UI — 0.875rem, weight 500, slight letter-spacing
- **Monospace:** JetBrains Mono — Used for code, metadata, and technical values

Scale:
- Hero: clamp(2.5rem, 5vw, 4rem)
- H1: 2.25rem
- H2: 1.5rem
- Body: 1rem / 1.6
- Small: 0.875rem

## Layout

- **Grid:** CSS Grid primary. Max-width containment: 1280px centered with 1.5rem side padding.
- **Spacing rhythm:** Balanced. Base unit: 0.5rem (8px).
- **Section vertical gaps:** clamp(4rem, 8vw, 8rem).
- **Hero layout:** Split-screen (text left, visual right).
- **Feature sections:** Zig-zag alternating text+image rows. No 3-equal-columns.
- **Mobile collapse:** All multi-column layouts collapse below 768px. No horizontal overflow.
- **z-index contract:** base (0) / sticky-nav (100) / overlay (200) / modal (300) / toast (500).

## Elevation & Depth

Fluent Design System, sombras sutis, gradientes dinâmicos, micro-interações suaves, tipografia clara (sans-serif), elementos adaptativos, animações de transição de dados, ícones minimalistas.

- **Physics:** Ease-out curves, 200-300ms duration. Smooth and predictable.
- **Entry animations:** Fade + translate-Y (16px → 0) over 420ms ease-out. Staggered cascades for lists: 80ms between items.
- **Hover states:** Subtle color shift + shadow adjustment over 200ms.
- **Page transitions:** Fade only (200ms).
- **Performance:** Only transform and opacity animated. No layout-triggering properties.

## Shapes

Base corner radius: 4px. See rounded tokens in front matter for the full scale.

## Components

- **Primary Button:** Rounded (4px) shape. Accent color fill. Hover: 8% darken + subtle lift shadow. Active: -1px translate tactile press. Font weight 600. No outer glows.
- **Secondary / Ghost Button:** Outline variant. 1.5px border in muted color. Text in primary color. Hover: subtle background fill.
- **Cards:** Rounded (4px) corners. Surface background. Subtle shadow (0 2px 12px rgba(0,0,0,0.06)). 1px border stroke.
- **Inputs:** Label above input. 1px border stroke. Focus ring: 2px accent color offset 2px. Error text below in semantic red. No floating labels.
- **Navigation:** Primary surface background. Active item: accent color indicator. Font weight 500 when active.
- **Skeletons:** Shimmer animation matching component dimensions. No circular spinners.
- **Empty States:** Icon-based composition with descriptive text and action button.

## Do's and Don'ts

- No emojis in UI — use icon system only (Lucide, Heroicons)
- No pure black (#000000) — use off-black or charcoal variants
- No oversaturated accent colors (saturation cap: 80%)
- No 3-column equal-width feature layouts — use zig-zag or asymmetric grid
- No `h-screen` — use `min-h-[100dvh]`
- No AI copywriting clichés: "Elevate", "Seamless", "Unleash", "Next-Gen"
- No broken external image links — use picsum.photos or inline SVG
- No generic lorem ipsum in demos

- Do Princípios Fluent Design
- Do Sombras sutis
- Do Gradientes dinâmicos
- Do Tipografia clara
- Do Elementos adaptativos
- Do Foco em produtividade com IA.

## Use Case

Landing pages, Websites modernas

<!-- Source: https://designmd.app.br/library/estilo-fluent-ai · designmd.app -->
