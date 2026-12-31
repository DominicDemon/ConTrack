import TemplateEditor from "@/components/internal/template-editor";
export default async function NewTemplatePage({
  searchParams,
}: {
  searchParams: Promise<{ parent?: string; replace?: string }>;
}) {
  const { parent, replace } = await searchParams;
  return <TemplateEditor parentId={parent} replaceId={replace} />;
}
