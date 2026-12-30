namespace DynamicFloorPlanSign.Common
{
    /// <summary>
    /// A texture of another mod that parts of a design are cut from, in texture coordinates of its own instead of the
    /// sign atlas's: a sign font's page or a mod sprite's picture. What the sign model samples is generated from it.
    /// </summary>
    internal abstract class SignPage
    {
        /// <summary>Unique per page, the same in every session.</summary>
        public abstract string Key { get; }

        /// <summary>What the log calls it.</summary>
        public abstract string Description { get; }
    }
}
