using Stride.Input;
using Stride.UI;
using Stride.UI.Panels;

namespace SimEngine.Game.Ui.Stride;

internal sealed partial class WorldEditorScene
{
    private Action? _updateDropdown;

    private void ConfirmDelete(StackPanel panel, string prompt, Action delete)
    {
        foreach (var field in _fields) field.IsSelectionActive = false;
        foreach (var item in panel.Children) item.Visibility = Visibility.Collapsed;
        var menu = new StackPanel { Orientation = Orientation.Vertical };
        panel.Children.Add(menu);
        Label(menu, "Confirm deletion", 22);
        Label(menu, prompt);
        Button(menu, "Cancel (Esc)", Close);
        Button(menu, "Confirm delete", Confirm);
        Label(menu, "Ctrl+Enter to confirm.");
        _updateDropdown = () =>
        {
            if (_game.Input.IsKeyPressed(Keys.Escape)) Close();
            else if (_game.Input.IsKeyDown(Keys.LeftCtrl) && _game.Input.IsKeyPressed(Keys.Enter)) Perform(Confirm);
        };

        void Confirm()
        {
            Close();
            delete();
        }

        void Close()
        {
            _updateDropdown = null;
            panel.Children.Remove(menu);
            foreach (var item in panel.Children) item.Visibility = Visibility.Visible;
        }
    }

    private void Dropdown(StackPanel panel, string title, int count, int selected, Func<int, string> name, Action<int> select,
        Action<int>? delete = null)
    {
        if (selected < 0) Open();
        else
        {
            Label(panel, title);
            Button(panel, $"{Short(name(selected))}   [v]", Open, true);
        }

        void Open()
        {
            foreach (var field in _fields) field.IsSelectionActive = false;
            foreach (var item in panel.Children) item.Visibility = Visibility.Collapsed;
            var menu = new StackPanel { Orientation = Orientation.Vertical };
            panel.Children.Add(menu);
            Label(menu, title, 22);
            if (delete != null) Label(menu, "Backup = automatic recovery copy of unsaved edits (.autosave).");
            if (selected >= 0) Label(menu, $"Current: {name(selected)}");
            var search = Field(menu, title switch
            {
                "Country" => "Search by name or tag",
                "State" => "Search by name or ID",
                _ => "Search",
            }, "");
            var results = new StackPanel { Orientation = Orientation.Vertical };
            menu.Children.Add(results);
            Button(menu, "Cancel (Esc)", Close);
            Label(menu, "Up / Down to navigate. Enter to select.");

            var pageSize = delete == null ? 9 : 6;
            var names = Enumerable.Range(0, count).Select(name).ToArray();
            var matches = Enumerable.Range(0, count).ToArray();
            var cursor = Math.Max(0, selected);
            var query = "";
            var focus = true;
            Draw();
            _updateDropdown = UpdateMenu;

            void UpdateMenu()
            {
                var input = _game.Input;
                if (input.IsKeyPressed(Keys.Escape) ||
                    input.IsMouseButtonPressed(MouseButton.Left) && input.MousePosition.X * 1280 < 1016)
                {
                    Close();
                    return;
                }
                if (focus)
                {
                    search.IsSelectionActive = true;
                    focus = false;
                }
                var text = search.Text.Trim();
                if (query != text)
                {
                    query = text;
                    matches = Enumerable.Range(0, count)
                        .Where(i => names[i].Contains(query, StringComparison.OrdinalIgnoreCase))
                        .OrderBy(i => names[i].IndexOf(query, StringComparison.OrdinalIgnoreCase)).ToArray();
                    cursor = 0;
                    Draw();
                }
                if (matches.Length == 0) return;
                if (input.IsKeyPressed(Keys.Down)) Move(1);
                if (input.IsKeyPressed(Keys.Up)) Move(-1);
                if (delete != null && input.IsKeyPressed(Keys.Delete) && search.Text.Length == 0)
                {
                    Perform(DeleteHighlighted);
                    return;
                }
                if (input.IsKeyPressed(Keys.Enter)) Perform(() => Choose(matches[cursor]));
            }

            void Move(int delta)
            {
                cursor = Math.Clamp(cursor + delta, 0, matches.Length - 1);
                Draw();
                focus = true;
            }

            void Draw()
            {
                results.Children.Clear();
                if (matches.Length == 0)
                {
                    Label(results, "No matches. Try a different search.");
                    return;
                }
                var first = cursor / pageSize * pageSize;
                var end = Math.Min(first + pageSize, matches.Length);
                Label(results, $"{first + 1}-{end} of {matches.Length}");
                for (var row = first; row < end; row++)
                {
                    var index = matches[row];
                    Button(results, Short(names[index]), () => Choose(index), row == cursor);
                }
                if (matches.Length > pageSize)
                    Pair(results, "Previous", () => Move(-pageSize), "Next", () => Move(pageSize));
                var highlighted = names[matches[cursor]];
                if (highlighted.Length > 22) Label(results, highlighted);
                if (delete != null) Button(results, "Delete highlighted...", DeleteHighlighted);
            }

            void DeleteHighlighted()
            {
                var index = matches[cursor];
                Close();
                delete?.Invoke(index);
            }

            void Choose(int index)
            {
                Close();
                if (index == selected) return;
                select(index);
                if (selected >= 0) _refresh = true;
            }

            void Close()
            {
                _updateDropdown = null;
                search.IsSelectionActive = false;
                _fields.Remove(search);
                panel.Children.Remove(menu);
                foreach (var item in panel.Children) item.Visibility = Visibility.Visible;
            }
        }

        static string Short(string text) => text.Length <= 22 ? text : text[..12] + "..." + text[^7..];
    }
}
