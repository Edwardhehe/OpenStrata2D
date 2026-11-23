using System.Globalization;
using System.Windows;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;

namespace Geo2D.App.Views;

/// <summary>分析工况的收敛准则：三条绝对范数、容差、最大迭代次数。取消时恢复打开前的控制项。</summary>
public partial class AnalysisControlWindow : Window
{
    bool _captured;
    bool _accept;
    AnalysisCaseEditorViewModel.ControlEdit _saved;

    public AnalysisControlWindow()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            _saved = Vm.CaptureControlEdit();
            _captured = true;
            TolBox.Text = Vm.ConvTol.ToString("G8", CultureInfo.InvariantCulture);
            IterBox.Text = Vm.ConvIter.ToString(CultureInfo.InvariantCulture);
        };
        Closed += (_, _) =>
        {
            if (_captured && !_accept)
                Vm.RestoreControlEdit(_saved);
        };
    }

    AnalysisCaseEditorViewModel Vm => (AnalysisCaseEditorViewModel)DataContext;

    private void Ok_OnClick(object sender, RoutedEventArgs e)
    {
        if (!double.TryParse(TolBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var tol) || tol <= 0)
        {
            Err.Text = Loc.Get("Conv.BadTol");
            return;
        }
        if (!int.TryParse(IterBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var iter) || iter < 1)
        {
            Err.Text = Loc.Get("Conv.BadIter");
            return;
        }
        if (Vm.ShowLoadSteps && !string.IsNullOrWhiteSpace(Vm.LoadStepsText)
            && (!int.TryParse(Vm.LoadStepsText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var steps) || steps < 1))
        {
            Err.Text = Loc.Get("Analysis.BadSteps");
            return;
        }
        if (Vm.ShowSrm && !string.IsNullOrWhiteSpace(Vm.SrmULimitText)
            && (!double.TryParse(Vm.SrmULimitText.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var ulim)
                || ulim <= 0 || !double.IsFinite(ulim)))
        {
            Err.Text = Loc.Get("Srm.BadULimit");
            return;
        }
        Vm.ConvTol = tol;
        Vm.ConvIter = iter;
        _accept = true;
        DialogResult = true;
    }
}
