import { Link } from "@tanstack/react-router"

import { ErrorBanner } from "@/components/shared/error-banner"
import { IconButton } from "@/components/shared/icon-button"
import { PageHeader } from "@/components/shared/page-header"

/**
 * The frame of the create and edit pages, centered: a header that stays at the top (back to Settings → Security, title,
 * the form's actions and error) and the content, both equally wide.
 */
export function SecurityRulePage({
  title,
  meta,
  description,
  actions,
  error,
  children,
}: {
  title: string
  meta?: React.ReactNode
  description: string
  actions?: React.ReactNode
  /** In the header, so it shows wherever the page is scrolled to. */
  error?: string | null
  children: React.ReactNode
}) {
  return (
    <div className="mx-auto flex w-full max-w-4xl flex-col gap-5 px-6 pt-5 pb-6">
      <PageHeader
        sticky
        // As wide as the cards, and the pixel of their outline that would show at its sides.
        className="-mx-px px-px"
        icon={
          <IconButton
            icon="back"
            label="Back to security rules"
            render={<Link to="/settings" search={{ tab: "security" }} />}
          />
        }
        title={title}
        meta={meta}
        description={description}
        actions={actions}
        toolbar={error && <ErrorBanner message={error} />}
      />
      {children}
    </div>
  )
}
