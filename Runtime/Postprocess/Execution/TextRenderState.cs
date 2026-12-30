using System;
using TMPro;

namespace TextPipeline.Postprocess
{
    /// <summary>Independently persistent parts of a segment. Character records do not upload mesh data.</summary>
    [Flags]
    public enum TextChannels
    {
        Characters = 1,
        Vertices = 2,
        Colors32 = 4,
        Uv0 = 8,
        Uv2 = 16
    }

    /// <summary>Owns one layout's snapshots. TMP retains its live character and mesh arrays.</summary>
    internal sealed class TextRenderState : IDisposable
    {
        private const TextChannels MeshChannels = TextChannels.Vertices | TextChannels.Colors32 |
                                                  TextChannels.Uv0 | TextChannels.Uv2;
        private readonly TMP_TextInfo _info;
        private readonly TMP_Text _host;
        private readonly TMP_CharacterInfo[] _characters;
        private readonly TMP_MeshInfo[] _meshes;
        private readonly TMP_MeshInfo[] _bindings;
        private readonly Snapshot _original;
        private Snapshot _baseline;
        private bool _invalidated;

        internal TextRenderState(TMP_TextInfo info)
        {
            _info = info ?? throw new ArgumentNullException(nameof(info));
            _host = info.textComponent;
            _characters = info.characterInfo;
            _meshes = info.meshInfo;
            _bindings = new TMP_MeshInfo[info.materialCount];
            if (_bindings.Length > 0) Array.Copy(_meshes, _bindings, _bindings.Length);
            _original = new Snapshot(_characters, info.characterCount, _bindings);
            // No second copy is needed until the first explicit freeze.
            _baseline = _original;
            if (_host != null) _host.OnPreRenderText += Invalidate;
        }

        private void Invalidate(TMP_TextInfo _) => _invalidated = true;

        internal bool Invalidated => _invalidated;

        internal bool IsCurrent
        {
            get
            {
                if (_invalidated || _info.characterInfo != _characters || _info.meshInfo != _meshes ||
                    _info.characterCount != _original.Characters.Length || _info.materialCount != _bindings.Length ||
                    (!ReferenceEquals(_host, null) && (_host == null || _host.textInfo != _info)))
                    return false;

                for (int i = 0; i < _bindings.Length; ++i)
                {
                    ref var live = ref _meshes[i];
                    ref var bound = ref _bindings[i];
                    if (live.vertexCount != bound.vertexCount || live.vertices != bound.vertices ||
                        live.colors32 != bound.colors32 || live.uvs0 != bound.uvs0 || live.uvs2 != bound.uvs2)
                        return false;
                }
                return true;
            }
        }

        internal void Restore()
        {
            EnsureCurrent();
            var chars = _baseline.Characters;
            if (chars.Length != 0) Array.Copy(chars, _characters, chars.Length);
            for (int i = 0; i < _bindings.Length; ++i)
                CopyMesh(_baseline.Meshes[i], _meshes[i], 0, _bindings[i].vertexCount, MeshChannels);
        }

        internal void Freeze(TextSegment segment, TextChannels channels, int offset, int count)
        {
            EnsureCurrent();
            if (segment.TextInfo != _info) throw new ArgumentException("Foreign layout.", nameof(segment));
            if (channels == 0 || (channels & ~(MeshChannels | TextChannels.Characters)) != 0)
                throw new ArgumentOutOfRangeException(nameof(channels));
            if (offset < 0 || offset > segment.CharacterCount)
                throw new ArgumentOutOfRangeException(nameof(offset));
            if (count < 0 || count > segment.CharacterCount - offset)
                throw new ArgumentOutOfRangeException(nameof(count));
            if (count == 0) return;

            if (_baseline == _original)
                _baseline = new Snapshot(_original.Characters, _original.Characters.Length, _original.Meshes);
            int start = segment.CharacterIndex + offset;
            if ((channels & TextChannels.Characters) != 0)
                Array.Copy(_characters, start, _baseline.Characters, start, count);
            if ((channels & MeshChannels) == 0) return;

            // Spaces can alias the next glyph's vertex index. Use the original visible glyph mapping.
            for (int i = start; i < start + count; ++i)
            {
                ref var glyph = ref _original.Characters[i];
                if (!glyph.isVisible) continue;
                int slot = glyph.materialReferenceIndex;
                int size = _host != null && _host.isVolumetricText && glyph.elementType == TMP_TextElementType.Character
                    ? 8 : 4;
                if ((uint)slot >= (uint)_bindings.Length || glyph.vertexIndex < 0 ||
                    glyph.vertexIndex > _bindings[slot].vertexCount - size)
                    throw new InvalidOperationException("Glyph no longer maps to an active mesh range.");
                CopyMesh(_meshes[slot], _baseline.Meshes[slot], glyph.vertexIndex, size, channels);
            }
        }

        // Freeze stores unscaled geometry. Apply once per composed frame, never on Redraw.
        internal void ScaleDisplacements(float referenceFontSize)
        {
            if (!(referenceFontSize > 0f)) return;
            bool volumetric = _host != null && _host.isVolumetricText;
            foreach (var glyph in _original.Characters)
            {
                if (!glyph.isVisible || !(glyph.pointSize > 0f) || glyph.pointSize == referenceFontSize)
                    continue;
                int slot = glyph.materialReferenceIndex;
                int start = glyph.vertexIndex;
                int count = volumetric && glyph.elementType == TMP_TextElementType.Character ? 8 : 4;
                var original = _original.Meshes[slot].vertices;
                var vertices = _meshes[slot].vertices;
                // Move the centroid without changing the shape, rotation or scale of the glyph.
                var delta = UnityEngine.Vector3.zero;
                for (int i = start; i < start + count; ++i)
                    delta += vertices[i] - original[i];
                var correction = delta * ((glyph.pointSize / referenceFontSize - 1f) / count);
                for (int i = start; i < start + count; ++i)
                    vertices[i] += correction;
            }
        }

        internal static void Upload(TMP_TextInfo info) =>
            info.textComponent.UpdateVertexData(TMP_VertexDataUpdateFlags.Vertices |
                TMP_VertexDataUpdateFlags.Colors32 | TMP_VertexDataUpdateFlags.Uv0 | TMP_VertexDataUpdateFlags.Uv2);

        private void EnsureCurrent()
        {
            if (!IsCurrent) throw new InvalidOperationException("The TMP layout has changed. Rebind the text.");
        }

        public void Dispose()
        {
            _invalidated = true;
            if (_host != null) _host.OnPreRenderText -= Invalidate;
        }

        private static void CopyMesh(in TMP_MeshInfo from, in TMP_MeshInfo to, int start, int count, TextChannels flags)
        {
            if (count == 0) return;
            if ((flags & TextChannels.Vertices) != 0) Array.Copy(from.vertices, start, to.vertices, start, count);
            if ((flags & TextChannels.Colors32) != 0) Array.Copy(from.colors32, start, to.colors32, start, count);
            if ((flags & TextChannels.Uv0) != 0) Array.Copy(from.uvs0, start, to.uvs0, start, count);
            if ((flags & TextChannels.Uv2) != 0) Array.Copy(from.uvs2, start, to.uvs2, start, count);
        }

        private sealed class Snapshot
        {
            internal readonly TMP_CharacterInfo[] Characters;
            internal readonly TMP_MeshInfo[] Meshes;

            internal Snapshot(TMP_CharacterInfo[] chars, int count, TMP_MeshInfo[] meshes)
            {
                Characters = Copy(chars, count);
                Meshes = new TMP_MeshInfo[meshes.Length];
                for (int i = 0; i < meshes.Length; ++i)
                {
                    ref var source = ref meshes[i];
                    int size = source.vertexCount;
                    Meshes[i] = new TMP_MeshInfo
                    {
                        vertexCount = size,
                        vertices = Copy(source.vertices, size),
                        colors32 = Copy(source.colors32, size),
                        uvs0 = Copy(source.uvs0, size),
                        uvs2 = Copy(source.uvs2, size)
                    };
                }
            }

            private static T[] Copy<T>(T[] source, int length)
            {
                if (length == 0) return Array.Empty<T>();
                var copy = new T[length];
                Array.Copy(source, copy, length);
                return copy;
            }
        }
    }
}
