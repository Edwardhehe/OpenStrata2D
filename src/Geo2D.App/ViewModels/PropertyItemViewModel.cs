using CommunityToolkit.Mvvm.ComponentModel;

namespace Geo2D.App.ViewModels;

/// <summary>属性面板。可编辑项带 <see cref="Key"/>，失焦后提交。</summary>
public partial class PropertyItemViewModel : ObservableObject
{
    [ObservableProperty]
    private string _name = "";

    [ObservableProperty]
    private string _value = "";

    /// <summary>提交用键；空 = 只读。</summary>
    public string? Key { get; set; }

    public bool IsReadOnly => string.IsNullOrEmpty(Key);

    /// <summary>用户改完值后调用（key, text）。</summary>
    public Action<string, string>? Commit { get; set; }

    public PropertyItemViewModel() { }

    public PropertyItemViewModel(string name, string? value)
    {
        Name = name;
        Value = value ?? "";
    }

    public PropertyItemViewModel(string key, string name, string? value, Action<string, string> commit)
        : this(name, value)
    {
        Key = key;
        Commit = commit;
    }
}
