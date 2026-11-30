import { coverUrl, isQishuiMedia } from './player.mjs';
export { isQishuiMedia };

const normalize = text => (text ?? '').normalize('NFKC').replace(/[\s,，、/;]+/g, '').toLowerCase();

export function resolveMediaTrack(media, cache, now = Date.now()) {
  if (!isQishuiMedia(media) || !media.title?.trim()) return null;
  const title = media.title.trim();
  const artist = media.artist?.trim() || 'Unknown artist';
  // Only attach a cached cover when the current system metadata matches it.
  const item = Object.values(cache ?? {}).flatMap(entry => entry?.playables ?? []).find(item =>
    normalize(item.name) === normalize(title)
    && (!media.artist || normalize(item.artists?.map(artist => artist.name).join(', ')) === normalize(media.artist)));
  const start = Number.isFinite(media.start) ? media.start : 0;
  const duration = Math.floor(media.end > start ? media.end - start : (item?.duration ?? 0) / 1000);
  const elapsed = media.playbackStatus === 4 && Number.isFinite(media.updatedAt)
    ? Math.max(0, now - media.updatedAt) / 1000 * (media.rate > 0 ? media.rate : 1) : 0;
  const position = Math.max(0, Math.min(duration || Infinity, (media.position ?? 0) - start + elapsed));
  const image = coverUrl(item?.cover_url);
  return {
    trackId: item?.id ?? `media:${title}\0${artist}`,
    title, artist, position, duration,
    timelineKnown: duration > 0,
    timelineEstimated: false,
    metadataSource: 'windows-media',
    ...(image ? { coverUrl: image } : {}),
  };
}
