using Game.Application;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.Map;

internal static class MapEntityPresentation
{
	private const string OverflowResourceTag = "map-marker-overflow";

	public static string ResolveLocationName(MapLocationDefinition location) =>
		location.Name ?? AssetResolver.ResolveCharacterName(location.Id);

	private static string? MarkerImage(MapLocationDefinition location, MapEventDefinition? mapEvent) =>
		mapEvent is null ? location.NoEventImage : mapEvent.Image ?? location.Picture;

	private static string? AvatarReference(MapLocationDefinition location, MapEventDefinition? mapEvent) =>
		MarkerImage(location, mapEvent) ?? (mapEvent is null ? null :
			AssetResolver.ResolveCharacterPortraitReferenceByCharacterId(location.Id));

	internal static Task PrepareAsync(MapEnterResult result, Func<bool> current)
	{
		var images = result.Locations.Select(item => AvatarReference(item.Location, item.Event));
		if (result.Map.Kind == MapKind.Large)
			images = images.Prepend(Game.State.Party.GetMember(Party.HeroCharacterId).Portrait);
		var queue = new Queue<string>(images.OfType<string>().Distinct(StringComparer.Ordinal));
		async Task LoadAsync()
		{
			while (current() && queue.TryDequeue(out var reference))
				await AssetResolver.PrepareExternalTextureAsync(reference, current);
		}
		return Task.WhenAll(LoadAsync(), LoadAsync());
	}

	public static MapEntityAvatarPresentation ResolveAvatar(
		Texture2D? defaultTexture,
		MapLocationDefinition location,
		MapEventDefinition? mapEvent)
	{
		var texture = AssetResolver.LoadTexture(AvatarReference(location, mapEvent));
		var overflow = texture is not null && MarkerImage(location, mapEvent) is { } image && HasOverflowTag(image);
		return new MapEntityAvatarPresentation(texture ?? defaultTexture, overflow);
	}

	private static bool HasOverflowTag(string resourceId)
	{
		var normalizedResourceId = resourceId.Trim();
		return !normalizedResourceId.Contains('/') &&
			Game.ContentRepository.TryGetResource(normalizedResourceId, out var resource) &&
			resource.Tags.Contains(OverflowResourceTag, StringComparer.Ordinal);
	}

	internal static TextureRect BindNotice(Control owner)
	{
		var notice = owner.GetNode<TextureRect>("%Notice");
		var player = owner.GetNode<AnimationPlayer>("%AnimationPlayer");
		var origin = notice.Position;
		notice.VisibilityChanged += () =>
		{
			if (notice.IsVisibleInTree())
				player.Play("default");
			else
			{
				player.Stop();
				notice.Position = origin;
			}
		};
		return notice;
	}

	internal static (bool ShowNotice, string Prefix, string Color, string Tooltip) Marker(
		(string MapId, MapLocationDefinition Location, MapEventDefinition? Event) location)
	{
		var marker = Game.Session.Quests.Markers.Resolve(location.MapId, location.Location, location.Event);
		if (marker is null) return (false, "", "ffffff", "");
		var (notice, prefix, color, status) = marker.Kind switch
		{
			MapMarkerKind.Tracked => (false, "◆ ", "ffde78", "追踪中"),
			MapMarkerKind.Available => (true, "", "ffffff", "可接取"),
			_ => (false, "◇ ", "eee2c9", "进行中"),
		};
		var detail = marker.Title.Length == 0 ? marker.Objective
			: $"{status} · {marker.Title}\n{marker.Objective}\n去处　{marker.Destination}";
		return (notice, prefix, color, $"[color=#{color}]{prefix}{detail.Replace("[", "[lb]")}[/color]");
	}

	public static string BuildTooltipText(
		(string MapId, MapLocationDefinition Location, MapEventDefinition? Event) location)
	{
		var description = !string.IsNullOrWhiteSpace(location.Event?.Description)
			? location.Event.Description
			: location.Location.Description ?? string.Empty;
		var consumedTimeSlots = Game.MapService.PreviewInteractionConsumedTimeSlots(location);
		var marker = Marker(location);
		if (marker.Tooltip != "") description = $"{marker.Tooltip}\n{description}".TrimEnd();
		if (consumedTimeSlots <= 0)
		{
			return description;
		}

		var costLine = $"[color=red]耗时：{FormatConsumedTimeSlots(consumedTimeSlots)}[/color]";
		return string.IsNullOrWhiteSpace(description)
			? costLine
			: $"{description}\n{costLine}";
	}

	private static string FormatConsumedTimeSlots(int timeSlots)
	{
		var days = timeSlots / 12;
		var remainingTimeSlots = timeSlots % 12;
		if (days <= 0)
		{
			return $"{remainingTimeSlots}个时辰";
		}

		return remainingTimeSlots <= 0
			? $"{days}天"
			: $"{days}天{remainingTimeSlots}个时辰";
	}
}

internal readonly record struct MapEntityAvatarPresentation(Texture2D? Texture, bool UseOverflow);
