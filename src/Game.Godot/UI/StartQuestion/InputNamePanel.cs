using System.Globalization;
using Game.Application;
using Game.Core.Story;
using Godot;

namespace Game.Godot.UI;

public partial class InputNamePanel : Control, IPanelBackHandler
{
	private readonly TaskCompletionSource<string?> _completion =
		new(TaskCreationOptions.RunContinuationsAsynchronously);

	private Label _hintLabel = null!;
	private LineEdit _nameEdit = null!;
	private TextureButton _ackButton = null!;
	private TextureButton? _cancelButton;
	private IDisposable? _saveLoadedSubscription;
	private Func<string, string?>? _validator;
	private bool _allowCancel;

	public override void _Ready()
	{
		_hintLabel = GetNode<Label>("%HintLabel");
		_nameEdit = GetNode<LineEdit>("%NameEdit");
		_ackButton = GetNode<TextureButton>("%AckButton");
		_ackButton.Pressed += Submit;
		_nameEdit.TextSubmitted += _ => Submit();
		_saveLoadedSubscription = Game.IsInitialized
			? Game.Session.Events.Subscribe<SaveLoadedEvent>(_ => CancelOrClose())
			: null;
	}

	public async Task<string> AwaitNameAsync(
		string characterId,
		string defaultName = "",
		CancellationToken cancellationToken = default)
	{
		ConfigurePrompt(
			$"请输入{characterId}名称",
			defaultName,
			placeholderText: string.Empty,
			allowCancel: false,
			validator: static text => string.IsNullOrWhiteSpace(text) ? "名称不能为空。" : null);
		return await AwaitCoreAsync(cancellationToken)
			?? throw new OperationCanceledException(cancellationToken);
	}

	public Task<string?> AwaitTextAsync(
		TextInputRequest request,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);
		ConfigurePrompt(
			request.PromptText,
			request.DefaultValue,
			request.PlaceholderText,
			request.AllowCancel,
			validator: text => !request.AllowEmpty && string.IsNullOrWhiteSpace(text)
				? "输入内容不能为空。"
				: null);
		return AwaitCoreAsync(cancellationToken);
	}

	public async Task<int?> AwaitIntegerAsync(
		IntegerInputRequest request,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);
		ConfigurePrompt(
			request.PromptText,
			request.DefaultValue.ToString(CultureInfo.InvariantCulture),
			placeholderText: string.Empty,
			request.AllowCancel,
			validator: text =>
			{
				if (!int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
					|| value < request.MinValue || value > request.MaxValue)
				{
					return $"请输入 {request.MinValue} 到 {request.MaxValue} 之间的整数。";
				}

				return null;
			});
		var raw = await AwaitCoreAsync(cancellationToken);
		return raw is null ? null : int.Parse(raw.Trim(), CultureInfo.InvariantCulture);
	}

	public void HandleBack()
	{
		if (_allowCancel)
		{
			Cancel();
		}
	}

	public override void _ExitTree()
	{
		_saveLoadedSubscription?.Dispose();
		_saveLoadedSubscription = null;
		if (!_completion.Task.IsCompleted)
		{
			if (_allowCancel)
			{
				_completion.TrySetResult(null);
			}
			else
			{
				_completion.TrySetCanceled();
			}
		}
	}

	private void ConfigurePrompt(
		string promptText,
		string defaultValue,
		string placeholderText,
		bool allowCancel,
		Func<string, string?>? validator)
	{
		_allowCancel = allowCancel;
		_validator = validator;
		_hintLabel.Text = promptText;
		if (promptText.Length > 10)
		{
			_hintLabel.AddThemeFontSizeOverride("font_size", 52);
			_hintLabel.OffsetLeft = 320f;
			_hintLabel.OffsetRight = 1560f;
			_hintLabel.HorizontalAlignment = HorizontalAlignment.Center;
			_hintLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		}

		_nameEdit.Text = defaultValue;
		_nameEdit.PlaceholderText = placeholderText;
		if (allowCancel && _cancelButton is null)
		{
			_nameEdit.OffsetLeft = 420f;
			_nameEdit.OffsetRight = 910f;
			_ackButton.OffsetLeft = 940f;
			_ackButton.OffsetRight = 1218f;

			var duplicate = (TextureButton)_ackButton.Duplicate();
			duplicate.UniqueNameInOwner = false;
			duplicate.Name = "CancelButton";
			duplicate.OffsetLeft = 1248f;
			duplicate.OffsetRight = 1526f;
			if (duplicate.GetNodeOrNull<Label>("Label") is { } label)
			{
				label.Text = "取消";
			}

			duplicate.Pressed += Cancel;
			_ackButton.GetParent().AddChild(duplicate);
			_cancelButton = duplicate;
		}

		_nameEdit.GrabFocus();
		_nameEdit.CaretColumn = _nameEdit.Text.Length;
	}

	private async Task<string?> AwaitCoreAsync(CancellationToken cancellationToken)
	{
		using var registration = cancellationToken.CanBeCanceled
			? cancellationToken.Register(() =>
			{
				if (_completion.TrySetCanceled(cancellationToken) && GodotObject.IsInstanceValid(this))
				{
					QueueFree();
				}
			})
			: default;

		return await _completion.Task;
	}

	private void Submit()
	{
		var text = _nameEdit.Text;
		var validationError = _validator?.Invoke(text);
		if (validationError is not null)
		{
			if (GodotObject.IsInstanceValid(UIRoot.Instance))
			{
				UIRoot.Instance.ShowSuggestion(validationError);
			}
			return;
		}

		if (_completion.TrySetResult(text))
		{
			QueueFree();
		}
	}

	private void Cancel()
	{
		if (_completion.TrySetResult(null))
		{
			QueueFree();
		}
	}

	private void CancelOrClose()
	{
		if (_allowCancel)
		{
			Cancel();
			return;
		}

		if (_completion.TrySetCanceled() && GodotObject.IsInstanceValid(this))
		{
			QueueFree();
		}
	}
}
