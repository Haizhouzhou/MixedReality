using NUnit.Framework;

namespace TwinInspector.Tests
{
    public sealed class SpaceDirectoryInputTests
    {
        [TestCase(InteractionPreferences.PressMode.Pinch)]
        [TestCase(InteractionPreferences.PressMode.Tap)]
        [TestCase(InteractionPreferences.PressMode.Both)]
        public void DirectoryUsesRayPinchAndOtherPagesKeepTheSavedMode(InteractionPreferences.PressMode saved)
        {
            Assert.That(InputRouter.ResolvePanelPressMode(saved,true),Is.EqualTo(InteractionPreferences.PressMode.Pinch));
            Assert.That(InputRouter.ResolvePanelPressMode(saved,false),Is.EqualTo(saved));
        }
    }
}
