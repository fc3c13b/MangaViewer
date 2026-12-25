using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace MangaViewer
{
    internal sealed class CustomFolderPickerDialog : Form
    {
        private readonly TextBox _pathBox;
        private readonly TreeView _treeView;
        private readonly ListBox _childList;
        private readonly Button _okButton;
        private bool _syncingTreeSelection;

        internal string? SelectedPath { get; private set; }

        internal CustomFolderPickerDialog(string initialPath)
        {
            Text = "フォルダーを選択";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = false;
            MaximizeBox = false;
            Width = 900;
            Height = 620;

            var rootLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3
            };
            rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            rootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(rootLayout);

            var pathPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                AutoSize = true
            };
            pathPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            pathPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            var pathLabel = new Label
            {
                Text = "パス:",
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(12, 12, 6, 8)
            };
            pathPanel.Controls.Add(pathLabel, 0, 0);

            _pathBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 8, 12, 8)
            };
            _pathBox.KeyDown += PathBox_KeyDown;
            pathPanel.Controls.Add(_pathBox, 1, 0);

            rootLayout.Controls.Add(pathPanel, 0, 0);

            var split = new SplitContainer
            {
                Dock = DockStyle.Fill,
                SplitterDistance = 420,
                Margin = new Padding(12, 0, 12, 0)
            };
            rootLayout.Controls.Add(split, 0, 1);

            _treeView = new TreeView
            {
                Dock = DockStyle.Fill,
                HideSelection = false
            };
            _treeView.BeforeExpand += TreeView_BeforeExpand;
            _treeView.AfterSelect += TreeView_AfterSelect;
            split.Panel1.Controls.Add(_treeView);

            _childList = new ListBox
            {
                Dock = DockStyle.Fill
            };
            _childList.DoubleClick += ChildList_DoubleClick;
            split.Panel2.Controls.Add(_childList);

            var buttonPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true,
                Padding = new Padding(12)
            };

            var cancelButton = new Button
            {
                Text = "キャンセル",
                DialogResult = DialogResult.Cancel,
                Width = 100
            };

            _okButton = new Button
            {
                Text = "OK",
                Width = 100
            };
            _okButton.Click += OkButton_Click;

            buttonPanel.Controls.Add(cancelButton);
            buttonPanel.Controls.Add(_okButton);
            rootLayout.Controls.Add(buttonPanel, 0, 2);

            AcceptButton = _okButton;
            CancelButton = cancelButton;

            LoadRootNodes();
            InitializeStartPath(initialPath);
        }

        private void InitializeStartPath(string initialPath)
        {
            if (string.IsNullOrWhiteSpace(initialPath))
            {
                return;
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(initialPath);
            }
            catch
            {
                return;
            }

            _pathBox.Text = fullPath;
            if (IsPotentiallySlowPath(fullPath))
            {
                return;
            }

            NavigateToPath(fullPath);
        }

        private void LoadRootNodes()
        {
            _treeView.Nodes.Clear();
            foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady))
            {
                string path = EnsureTrailingSlash(drive.RootDirectory.FullName);
                var node = new TreeNode(path) { Tag = path };
                AddPlaceholder(node);
                _treeView.Nodes.Add(node);
            }
        }

        private static string EnsureTrailingSlash(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return path;
            }

            if (path.Length == 2 && path[1] == ':')
            {
                return path + Path.DirectorySeparatorChar;
            }

            return path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        }

        private static bool IsPlaceholderNode(TreeNode node)
        {
            return node.Nodes.Count == 1 && Equals(node.Nodes[0].Tag, "__placeholder__");
        }

        private static void AddPlaceholder(TreeNode node)
        {
            node.Nodes.Clear();
            node.Nodes.Add(new TreeNode("...") { Tag = "__placeholder__" });
        }

        private void TreeView_BeforeExpand(object? sender, TreeViewCancelEventArgs e)
        {
            if (e.Node == null)
            {
                return;
            }

            PopulateChildNodes(e.Node);
        }

        private void TreeView_AfterSelect(object? sender, TreeViewEventArgs e)
        {
            if (_syncingTreeSelection)
            {
                return;
            }

            if (e.Node == null)
            {
                return;
            }

            var path = e.Node.Tag as string;
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            _pathBox.Text = path;
            PopulateChildList(path);
        }

        private void PopulateChildNodes(TreeNode node)
        {
            if (!IsPlaceholderNode(node))
            {
                return;
            }

            var path = node.Tag as string;
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            node.Nodes.Clear();
            foreach (var child in EnumerateSubDirectories(path))
            {
                var childNode = new TreeNode(Path.GetFileName(child)) { Tag = child };
                AddPlaceholder(childNode);
                node.Nodes.Add(childNode);
            }
        }

        private void PopulateChildList(string path)
        {
            _childList.BeginUpdate();
            _childList.Items.Clear();

            foreach (var child in EnumerateSubDirectories(path))
            {
                _childList.Items.Add(child);
            }

            _childList.EndUpdate();
        }

        private static string[] EnumerateSubDirectories(string path)
        {
            try
            {
                return Directory.GetDirectories(path)
                    .OrderBy(p => p, StringComparer.CurrentCultureIgnoreCase)
                    .ToArray();
            }
            catch
            {
                return Array.Empty<string>();
            }
        }

        private static bool IsPotentiallySlowPath(string path)
        {
            try
            {
                string root = Path.GetPathRoot(path) ?? string.Empty;
                if (string.IsNullOrEmpty(root))
                {
                    return true;
                }

                var drive = new DriveInfo(root);
                return drive.DriveType == DriveType.Network;
            }
            catch
            {
                return true;
            }
        }

        private void ChildList_DoubleClick(object? sender, EventArgs e)
        {
            if (_childList.SelectedItem is not string path)
            {
                return;
            }

            NavigateToPath(path);
        }

        private void PathBox_KeyDown(object? sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                NavigateToPath(_pathBox.Text);
            }
        }

        private void NavigateToPath(string? targetPath)
        {
            if (string.IsNullOrWhiteSpace(targetPath))
            {
                return;
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(targetPath);
            }
            catch
            {
                return;
            }

            if (!Directory.Exists(fullPath))
            {
                return;
            }

            fullPath = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string rootPath = Path.GetPathRoot(fullPath) ?? string.Empty;
            if (string.IsNullOrEmpty(rootPath))
            {
                return;
            }

            rootPath = EnsureTrailingSlash(rootPath);
            var rootNode = _treeView.Nodes
                .Cast<TreeNode>()
                .FirstOrDefault(n => string.Equals((n.Tag as string) ?? string.Empty, rootPath, StringComparison.OrdinalIgnoreCase));
            if (rootNode == null)
            {
                return;
            }

            _syncingTreeSelection = true;
            try
            {
                TreeNode current = rootNode;
                string currentPath = rootPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                var segments = fullPath.Substring(rootPath.Length).Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);

                foreach (var segment in segments)
                {
                    PopulateChildNodes(current);
                    var next = current.Nodes
                        .Cast<TreeNode>()
                        .FirstOrDefault(n => string.Equals(Path.GetFileName((n.Tag as string) ?? string.Empty), segment, StringComparison.OrdinalIgnoreCase));
                    if (next == null)
                    {
                        break;
                    }

                    current = next;
                    currentPath = (current.Tag as string) ?? currentPath;
                }

                _treeView.SelectedNode = current;
                current.Expand();
                current.EnsureVisible();
                _pathBox.Text = currentPath;
                PopulateChildList(currentPath);
            }
            finally
            {
                _syncingTreeSelection = false;
            }
        }

        private void OkButton_Click(object? sender, EventArgs e)
        {
            string path = _pathBox.Text.Trim();
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path))
            {
                MessageBox.Show(this, "有効なフォルダーを選択してください。", "フォルダー選択", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            SelectedPath = path;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
