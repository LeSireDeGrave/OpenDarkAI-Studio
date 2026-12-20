namespace Studio;

internal sealed partial class StudioWindow
{
    private void RenderMarkdown()
    {
        if (selectedTool != "chat") return;
        markdown.Update(string.Join("\n\n", new[] { transcript.Text, string.IsNullOrEmpty(answer.Text) ? "" :
            "### " + Ui.T("Réponse") + "\n" + answer.Text }.Where(s => !string.IsNullOrWhiteSpace(s))), appearance.ReadingSize);
    }
}
