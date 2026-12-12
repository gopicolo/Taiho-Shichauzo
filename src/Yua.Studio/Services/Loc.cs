using System.ComponentModel;
using System.Globalization;

namespace Yua.Studio.Services;

/// <summary>
/// UI strings in English and Brazilian Portuguese. Bind in XAML with
/// <c>{Binding [Key], Source={x:Static s:Loc.Instance}}</c>; switching
/// <see cref="Language"/> refreshes every bound string.
/// </summary>
public sealed class Loc : INotifyPropertyChanged
{
    public static Loc Instance { get; } = new();

    public static readonly string[] Languages = ["en", "pt"];

    private string _language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "pt" ? "pt" : "en";

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Language
    {
        get => _language;
        set
        {
            if (value == _language || !Languages.Contains(value)) return;
            _language = value;
            // Bindings to an indexer listen for "Item" or "Item[]" depending on the framework.
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item"));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
        }
    }

    public string this[string key] =>
        Strings.TryGetValue(key, out var s) ? (_language == "pt" ? s.Pt : s.En) : key;

    public string Format(string key, params object[] args) => string.Format(this[key], args);

    private static readonly Dictionary<string, (string En, string Pt)> Strings = new()
    {
        ["Subtitle"] = ("You're Under Arrest · PlayStation · translation studio", "You're Under Arrest · PlayStation · estúdio de tradução"),
        ["TabProject"] = ("Project", "Projeto"),
        ["TabEditor"] = ("Editor", "Editor"),
        ["TabExecutable"] = ("Executable (VWF)", "Executável (VWF)"),
        ["Browse"] = ("Browse…", "Procurar…"),

        ["DatFolder"] = ("Original scripts", "Scripts originais"),
        ["DatFolderHint"] = ("The extracted disc (or its DATA folder) — scripts are found in every subfolder and never modified", "O disco extraído (ou a pasta DATA dele) — os scripts são achados em todas as subpastas e nunca são alterados"),
        ["SheetFolder"] = ("Translation sheets", "Textos para traduzir"),
        ["SheetFolderHint"] = ("Where the .txt sheets you translate are kept", "Onde ficam os .txt que você traduz"),
        ["OutFolder"] = ("Repack output", "Saída (repack)"),
        ["OutFolderHint"] = ("Translated .DAT files are written here in the disc's folders (DATA/EDATA, …)", "Os .DAT traduzidos saem aqui já nas pastas do disco (DATA/EDATA, …)"),
        ["FontFolder"] = ("Game fonts", "Fontes do jogo"),
        ["FontFolderHint"] = ("Optional: DATA\\FONT from the disc (JIS_A.DAT …), found automatically near the other folders. Used for the preview and width check.", "Opcional: DATA\\FONT do disco (JIS_A.DAT …), encontrada sozinha perto das outras pastas. Usada no preview e na checagem de largura."),

        ["Extract"] = ("1 · Extract to sheets", "1 · Extrair para TXT"),
        ["Repack"] = ("2 · Repack", "2 · Reempacotar"),
        ["CheckWidths"] = ("Check widths", "Checar largura"),
        ["SelfTest"] = ("Round-trip test", "Testar ida e volta"),
        ["Workflow"] = ("1. Pick the four folders (they are remembered).\n2. Extract once to create one sheet per script — extracting again overwrites translations (a backup is made).\n3. Translate in the Editor tab: live text-box preview, width and marker checks.\n4. Repack to build the translated .DAT files.\n5. Executable tab: apply the variable-width font patch.",
                         "1. Escolha as quatro pastas (ficam salvas).\n2. Extraia uma vez para criar um .txt por script — extrair de novo sobrescreve as traduções (é feito um backup).\n3. Traduza na aba Editor: preview da caixa em tempo real, checagem de largura e de marcadores.\n4. Reempacote para gerar os .DAT traduzidos.\n5. Aba Executável: aplique o patch de fonte de largura variável."),

        ["Files"] = ("Scripts", "Scripts"),
        ["Scene"] = ("scene", "cena"),
        ["Search"] = ("Search original or translation…", "Buscar no original ou na tradução…"),
        ["FilterAll"] = ("All", "Todas"),
        ["FilterPending"] = ("Pending", "Pendentes"),
        ["FilterDone"] = ("Translated", "Traduzidas"),
        ["FilterProblems"] = ("Problems", "Com problema"),
        ["Original"] = ("Original", "Original"),
        ["Translation"] = ("Translation", "Tradução"),
        ["EditorKeys"] = ("Enter = line break (%R) · Ctrl+Enter = next pending · Ctrl+↑/↓ = previous/next · Ctrl+S = save",
                          "Enter = quebra de linha (%R) · Ctrl+Enter = próxima pendente · Ctrl+↑/↓ = anterior/próxima · Ctrl+S = salvar"),
        ["Previous"] = ("◀ Previous", "◀ Anterior"),
        ["Next"] = ("Next ▶", "Próxima ▶"),
        ["NextPending"] = ("Next pending ⏭", "Próxima pendente ⏭"),
        ["CopyOriginal"] = ("Copy original", "Copiar original"),
        ["Clear"] = ("Clear", "Limpar"),
        ["Preview"] = ("Text box preview", "Preview da caixa"),
        ["Font"] = ("Font", "Fonte"),
        ["PreviewLegend"] = ("Red area on the right: past 320 px (the game cuts it).\nRed rows below: more lines than the box shows.",
                             "Área vermelha à direita: passou de 320 px (o jogo corta).\nLinhas vermelhas embaixo: mais linhas do que a caixa mostra."),
        ["LineWidth"] = ("Line {0}: {1}/{2} px", "Linha {0}: {1}/{2} px"),
        ["NameWidth"] = ("Name plate: {0}/{1} px (cut off in game; shorten it)", "Placa de nome: {0}/{1} px (é cortada no jogo; encurte)"),
        ["TooManyLines"] = ("{0} lines (the box shows {1})", "{0} linhas (a caixa mostra {1})"),
        ["PendingHint"] = ("Pending — type the translation.", "Pendente — digite a tradução."),
        ["NoFont"] = ("Pick the game fonts folder to see widths.", "Escolha a pasta de fontes para ver as larguras."),
        ["StatusPending"] = ("Pending", "Pendente"),
        ["StatusOk"] = ("Translated", "Traduzida"),
        ["StatusWarn"] = ("Too wide", "Estoura a caixa"),
        ["StatusError"] = ("Error", "Erro"),
        ["Totals"] = ("{0}/{1} lines translated ({2:0.0}%)", "{0}/{1} linhas traduzidas ({2:0.0}%)"),
        ["TotalsProblems"] = ("  ·  {0} with problems", "  ·  {0} com problema"),
        ["NoSheets"] = ("No sheets loaded", "Nenhum .txt carregado"),
        ["AllDone"] = ("{0}: no pending lines. 🎉", "{0}: nenhuma linha pendente. 🎉"),

        ["ExeTitle"] = ("Apply the variable-width font to the game executable", "Aplicar a fonte de largura variável no executável do jogo"),
        ["ExeHint"] = ("SLPM_867.82 (disc 1) or SLPM_867.83 (disc 2) — they are identical; an executable patched by an earlier version also works. The VWF patch is applied and the translated menu/help texts of the SLPM_EXE sheet are written in. The new file keeps the same name (it grows a little when long translations need room); import it into the disc image (for example with CDMage).",
                       "SLPM_867.82 (disco 1) ou SLPM_867.83 (disco 2) — são idênticos; um executável já patcheado por versão anterior também serve. Aplica o VWF e grava os textos de menus/ajuda traduzidos no arquivo SLPM_EXE. O arquivo novo sai com o mesmo nome (cresce um pouco quando traduções longas precisam de espaço); importe na imagem do disco (por exemplo com o CDMage)."),
        ["ExePath"] = ("Original executable", "Executável original"),
        ["ExePathHint"] = ("SLPM_867.82 or SLPM_867.83 copied from the disc", "SLPM_867.82 ou SLPM_867.83 tirado do disco"),
        ["ExeOut"] = ("Save to", "Salvar em"),
        ["ExeOutHint"] = ("Folder for the patched executable", "Pasta onde o executável com VWF será criado"),
        ["ApplyVwf"] = ("Apply VWF patch", "Aplicar VWF"),
        ["ExeApplied"] = ("✓ Patch applied: {0}", "✓ Patch aplicado: {0}"),
        ["ExeUpgraded"] = ("✓ Older patch upgraded to the current version: {0}", "✓ Patch antigo atualizado para a versão atual: {0}"),
        ["ExeAlready"] = ("This executable already has the patch.", "Esse executável já está com o patch."),
        ["ExeUnknown"] = ("Unknown executable. Use the original SLPM_867.82 / SLPM_867.83.", "Executável desconhecido. Use o SLPM_867.82 / SLPM_867.83 original."),
        ["ExeSameFolder"] = ("Pick a folder different from the original's.", "Escolha uma pasta diferente da do original."),

        ["TabNames"] = ("Names", "Nomes"),
        ["NamesTitle"] = ("Speaker names", "Nomes dos personagens"),
        ["NamesHint"] = ("Translate each name once: every name plate in the game uses it, including on lines you haven't translated yet. Blank keeps the original. Saved to names.txt in the sheets folder.",
                         "Traduza cada nome uma vez: todas as placas de nome do jogo usam essa tradução, inclusive em falas ainda não traduzidas. Em branco mantém o original. Fica salvo em names.txt, na pasta de textos."),
        ["NameSearch"] = ("Search names…", "Buscar nomes…"),
        ["NameOriginal"] = ("Original", "Original"),
        ["NameTranslation"] = ("Translation", "Tradução"),
        ["NameUses"] = ("Lines", "Falas"),
        ["NamesSummary"] = ("{0}/{1} names translated · {2} name plates covered", "{0}/{1} nomes traduzidos · {2} placas cobertas"),
        ["Speaker"] = ("Speaker: {0} → {1} (Names tab). Type only what is said.", "Quem fala: {0} → {1} (aba Nomes). Digite só a fala."),
        ["SpeakerUntranslated"] = ("Speaker: {0}, not translated yet (Names tab). Type only what is said.", "Quem fala: {0}, ainda sem tradução (aba Nomes). Digite só a fala."),
        ["ChoicePlate"] = ("Choice", "Escolha"),
        ["ChoiceHint"] = ("Choice menu: {0} options, one per line (keep {0} lines).", "Menu de escolha: {0} opções, uma por linha (mantenha {0} linhas)."),
        ["FontDetected"] = ("Found automatically.", "Encontrada automaticamente."),
        ["Language"] = ("Language", "Idioma"),
        ["Yes"] = ("Yes", "Sim"),
        ["No"] = ("No", "Não"),
        ["Ok"] = ("OK", "OK"),
        ["MissingFolder"] = ("Pick the '{0}' folder in the Project tab.", "Escolha a pasta '{0}' na aba Projeto."),
        ["ConfirmExtract"] = ("The sheet folder already has {0} .txt files.\n\nExtracting again rebuilds them with the current version of the tool. Your translations are carried into the new sheets; everything is backed up to the 'backup' folder first, and any line that can't be placed is listed in backup/<date>/UNMATCHED.txt.\n\nContinue?",
                              "A pasta de textos já tem {0} arquivos .txt.\n\nExtrair de novo refaz esses arquivos com a versão atual da ferramenta. Suas traduções são levadas para os arquivos novos; tudo é copiado antes para a pasta 'backup', e qualquer linha que não puder ser encaixada fica listada em backup/<data>/UNMATCHED.txt.\n\nContinuar?"),
        ["SheetMismatch"] = ("{0}: the sheet doesn't match its recipe (it came from another version of the tool), so lines show false problems. Click Extract: your translations are kept and everything lines up again.",
                             "{0}: o arquivo não bate com a receita (veio de outra versão da ferramenta), por isso aparecem problemas falsos. Clique em Extrair: suas traduções são mantidas e tudo volta a se alinhar."),
        ["ExeBytes"] = ("Executable text: {0}/{1} bytes (each character takes 2; spaces too)", "Texto do executável: {0}/{1} bytes (cada caractere ocupa 2; espaços também)"),
        ["ExeBytesMovable"] = ("Executable text: {0} bytes ({1} fit in place; longer texts are moved to the end of the executable automatically)",
                               "Texto do executável: {0} bytes (cabem {1} no lugar original; se passar, o texto é movido para o fim do executável automaticamente)"),
        ["ExeCells"] = ("This screen draws every character in a fixed 16 px cell (no proportional font): up to {0} characters per line.",
                        "Esta tela desenha cada caractere numa célula fixa de 16 px (sem fonte proporcional): até {0} caracteres por linha."),
        ["CaptionHint"] = ("Caption banner (top of the screen): one line, up to {0} px.", "Legenda/faixa no topo da tela: uma linha, até {0} px."),
        ["ConfirmRepack"] = ("{0} line(s) have errors; their scripts will fail to repack:\n\n{1}\n\nRepack anyway?",
                             "{0} linha(s) com erro; os scripts delas vão falhar no repack:\n\n{1}\n\nReempacotar mesmo assim?"),
        ["SaveFailed"] = ("Couldn't save {0}: {1}", "Não consegui salvar {0}: {1}"),
    };
}
