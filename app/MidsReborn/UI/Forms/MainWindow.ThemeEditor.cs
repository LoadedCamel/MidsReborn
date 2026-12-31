using Mids_Reborn.UI.Forms.WindowMenuItems;

namespace Mids_Reborn.UI.Forms;

public partial class MainWindow2
{
    private frmThemeEditor? _themeEditor;

    private void ShowThemeEditor()
    {
        if (_themeEditor is { IsDisposed: false })
        {
            _themeEditor.Activate();
            return;
        }

        _themeEditor = new frmThemeEditor();
        if (_themeMenu is not null) _themeMenu.Enabled = false;
        _themeEditor.FormClosed += (_, _) =>
        {
            _themeEditor = null;
            if (_themeMenu is not null)
            {
                _themeMenu.Enabled = true;
                PopulateThemeMenuItems();
                UpdateCheckedTheme();
            }
        };
        _themeEditor.Show(this);
    }
}
