using CommunityToolkit.Mvvm.ComponentModel;

namespace Geo2D.App.ViewModels;

/// <summary>属性面板下拉项。Id 写入模型，Label 给界面。</summary>
public sealed record PropChoice(string Id, string Label);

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

    /// <summary>非空时这一行用下拉，不用自由文本。</summary>
    public IReadOnlyList<PropChoice>? Choices { get; init; }

    public bool HasChoices => Choices is { Count: > 0 };

    /// <summary>下拉显示本地化标签，文本行仍显示值。</summary>
    public string Display => Choices?.FirstOrDefault(c => c.Id == Value)?.Label ?? Value;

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

    public PropertyItemViewModel(string key, string name, string? value, IReadOnlyList<PropChoice> choices, Action<string, string> commit)
        : this(key, name, value, commit)
    {
        Choices = choices;
    }

    partial void OnValueChanged(string value) => OnPropertyChanged(nameof(Display));
}
