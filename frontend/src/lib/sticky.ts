/**
 * Classes of a block that stays at the top while the page scrolls as usual: it sticks to the top of the app's content
 * scroller (under the app header), covers the page's padding with the background so content passing under it does
 * not show through, and sits above that content. By the page's padding: list pages `px-6 pt-5`, detail pages `p-6`.
 * Full class names, so Tailwind keeps them.
 */
export const STICKY_TOP = {
  list: "sticky top-0 z-10 -mx-6 -mt-5 bg-background px-6 pt-5",
  detail: "sticky top-0 z-10 -mx-6 -mt-6 bg-background px-6 pt-6",
} as const

export type StickyPadding = keyof typeof STICKY_TOP
