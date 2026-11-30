using UnityEngine;
namespace TwinInspector
{
    /// <summary>Persisted enum/string identity is shared by world glyphs and both UI representations.</summary>
    public static class AnnotationTypes
    {
        public static string Prefix(AnnotationType type) => L.Get(type==AnnotationType.Missing?"type.glyph.minusMissing":type==AnnotationType.New?"type.glyph.plusNew":type==AnnotationType.Changed?"type.glyph.changed":type==AnnotationType.Remove?"type.glyph.remove":type==AnnotationType.Keep?"type.glyph.keep":"type.glyph.note");
        public static Color Colour(AnnotationType type)
        {
            string hex=type==AnnotationType.Missing?"#E30613":type==AnnotationType.New?"#0046E6":type==AnnotationType.Changed?"#F2B600":type==AnnotationType.Remove?"#E35F00":type==AnnotationType.Keep?"#1E8C45":"#6F6E69";
            ColorUtility.TryParseHtmlString(hex,out var colour); return colour;
        }
    }
}
