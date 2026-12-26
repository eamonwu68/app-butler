using AppButler.Core.Models;

namespace AppButler.ViewModels;

public enum UpdateItemState
{
    Pending,
    Preparing,
    Downloading,
    Installing,
    Success,
    Failed,
    Cancelled,
}

public sealed class UpdateItemViewModel : ObservableObject
{
    private bool _isSelected;
    private UpdateItemState _state = UpdateItemState.Pending;
    private string _progressText = string.Empty;
    private string _errorText = string.Empty;
    private double _progressValue;
    private string _stageCaption = string.Empty;
    private bool _isPaused;

    public UpdateItemViewModel(AppItemViewModel app)
    {
        App = app;
    }

    public event Action? SelectionChanged;
    public AppItemViewModel App { get; }
    public InstalledApp Model => App.Model;

    public string Name => App.Name;
    public string IconPath => App.IconPath;
    public string Initial => App.Initial;
    public string PublisherDisplay => App.PublisherDisplay;
    public string InstalledVersionDisplay => App.InstalledVersionDisplay;
    public string LatestVersionDisplay => App.LatestVersionDisplay;
    public string GapBadgeText => App.GapBadgeText;
    public string SourceShort => App.SourceShort;
    public string SourceBackground => App.SourceBackground;
    public string SourceForeground => App.SourceForeground;
    public string SourceTooltip => App.SourceTooltip;
    public string SourceDetail => App.SourceDetail;
    public string SourceName => App.SourceName;
    public bool HasReleaseNotes => App.HasReleaseNotes;
    public string ReleaseNotesUrl => App.ReleaseNotesUrl;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value))
            {
                OnPropertyChanged(nameof(SelectionStateLabel));
                SelectionChanged?.Invoke();
            }
        }
    }

    public UpdateItemState State
    {
        get => _state;
        private set
        {
            if (SetProperty(ref _state, value))
            {
                SetPaused(false);
                OnPropertiesChanged(nameof(IsBusy), nameof(IsFinished), nameof(ShowProgress), nameof(ShowError),
                    nameof(ResultLabel), nameof(ProgressColor), nameof(SelectionEnabled));
            }
        }
    }

    public bool IsPaused => _isPaused;
    public bool IsBusy => State is UpdateItemState.Preparing or UpdateItemState.Downloading or UpdateItemState.Installing;
    public bool IsFinished => State is UpdateItemState.Success or UpdateItemState.Failed or UpdateItemState.Cancelled;
    public bool ShowProgress => State != UpdateItemState.Pending;
    public bool ShowError => State is UpdateItemState.Failed or UpdateItemState.Cancelled && !string.IsNullOrWhiteSpace(ErrorText);
    public bool SelectionEnabled => State == UpdateItemState.Pending;
    public string SelectionStateLabel => State switch
    {
        UpdateItemState.Success => "已完成",
        UpdateItemState.Failed => "失败",
        UpdateItemState.Cancelled => "已取消",
        UpdateItemState.Preparing => "准备中",
        UpdateItemState.Downloading => "下载中",
        UpdateItemState.Installing => "安装中",
        _ => IsSelected ? "已选择" : "未选择",
    };

    public string ProgressText
    {
        get => _progressText;
        private set
        {
            if (SetProperty(ref _progressText, value))
            {
                OnPropertiesChanged(nameof(ShowError));
            }
        }
    }

    public string ErrorText
    {
        get => _errorText;
        private set
        {
            if (SetProperty(ref _errorText, value))
            {
                OnPropertiesChanged(nameof(ShowError));
            }
        }
    }

    public string StageCaption
    {
        get => _stageCaption;
        private set => SetProperty(ref _stageCaption, value);
    }

    public double ProgressValue
    {
        get => _progressValue;
        private set => SetProperty(ref _progressValue, value);
    }

    public string ProgressColor => State switch
    {
        _ when IsPaused => "#D9A13D",
        UpdateItemState.Failed => "#D14343",
        UpdateItemState.Cancelled => "#93A29B",
        UpdateItemState.Success => "#17B978",
        _ => "#17B978",
    };

    public string ResultLabel => State switch
    {
        _ when IsPaused => "已暂停",
        UpdateItemState.Success => "更新成功",
        UpdateItemState.Failed => "更新失败",
        UpdateItemState.Cancelled => "已取消",
        UpdateItemState.Downloading => "下载中",
        UpdateItemState.Installing => "安装中",
        UpdateItemState.Preparing => "准备中",
        _ => string.Empty,
    };

    public void BeginBatch()
    {
        SetPaused(false);
        ErrorText = string.Empty;
        ProgressValue = 0;
        ProgressText = "排队等待更新…";
        StageCaption = "等待";
        State = UpdateItemState.Pending;
    }

    public void ApplyProgress(UpdateProgress progress)
    {
        if (IsFinished)
        {
            return;
        }

        if (progress.Stage == "Paused")
        {
            SetPaused(true);
            StageCaption = "已暂停";
            ProgressText = string.IsNullOrWhiteSpace(progress.Message) ? "已暂停，等待继续…" : progress.Message;
            ErrorText = string.Empty;
            OnPropertyChanged(nameof(StageCaption));
            return;
        }

        SetPaused(false);
        switch (progress.Stage)
        {
            case "Preparing":
                State = UpdateItemState.Preparing;
                ProgressValue = 4;
                StageCaption = "准备";
                ProgressText = string.IsNullOrWhiteSpace(progress.Message) ? "正在准备更新方案…" : progress.Message;
                ErrorText = string.Empty;
                break;
            case "Downloading":
                State = UpdateItemState.Downloading;
                ProgressValue = progress.Percent.HasValue
                    ? Math.Clamp(progress.Percent.Value * 0.86, 3, 86)
                    : 34;
                StageCaption = "下载";
                ProgressText = string.IsNullOrWhiteSpace(progress.Message) ? "正在下载安装包…" : progress.Message;
                ErrorText = string.Empty;
                break;
            case "Installing":
                State = UpdateItemState.Installing;
                ProgressValue = 92;
                StageCaption = "安装";
                ProgressText = string.IsNullOrWhiteSpace(progress.Message) ? "正在静默安装…" : progress.Message;
                ErrorText = string.Empty;
                break;
            case "Completed":
                State = UpdateItemState.Success;
                ProgressValue = 100;
                StageCaption = "完成";
                ProgressText = "更新完成";
                ErrorText = string.Empty;
                break;
            case "Cancelled":
                State = UpdateItemState.Cancelled;
                StageCaption = "取消";
                ProgressText = "已取消";
                ErrorText = progress.Message;
                break;
            case "Failed":
                State = UpdateItemState.Failed;
                StageCaption = "失败";
                ProgressText = "更新未完成";
                ErrorText = progress.Message;
                break;
        }
    }

    public void ApplyResult(HistoryRecord record)
    {
        SetPaused(false);
        switch (record.Outcome)
        {
            case UpdateOutcome.Success:
                State = UpdateItemState.Success;
                ProgressValue = 100;
                StageCaption = "完成";
                ProgressText = string.IsNullOrWhiteSpace(record.Note) ? "更新完成" : record.Note;
                ErrorText = string.Empty;
                break;
            case UpdateOutcome.Warning:
                State = UpdateItemState.Success;
                ProgressValue = 100;
                StageCaption = "完成";
                ProgressText = "更新完成，建议核对版本";
                ErrorText = record.Note;
                break;
            case UpdateOutcome.Cancelled:
                State = UpdateItemState.Cancelled;
                StageCaption = "取消";
                ProgressText = "已取消";
                ErrorText = record.Error;
                break;
            default:
                State = UpdateItemState.Failed;
                StageCaption = "失败";
                ProgressText = "更新未完成";
                ErrorText = record.Error;
                break;
        }
    }

    private void SetPaused(bool value)
    {
        if (_isPaused == value)
        {
            return;
        }

        _isPaused = value;
        OnPropertiesChanged(nameof(IsPaused), nameof(ResultLabel), nameof(ProgressColor));
    }
}
