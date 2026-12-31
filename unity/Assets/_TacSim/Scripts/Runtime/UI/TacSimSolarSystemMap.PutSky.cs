namespace TacSim.UI
{
    /// <summary>Puts the picture of the sky into the solar chart, and passes on what older callers ask of it.</summary>
    public sealed partial class TacSimSolarSystemMap
    {
        private TacSimChartSky _sky;

        partial void PutSky() => SkyView = _sky = new TacSimChartSky(Chart.Sky, Font, Pick, AskForChart);

        public bool IsTilted3D => _sky != null && _sky.IsTilted;
        public float Zoom => _sky != null ? _sky.Zoom : 1f;
        /// <summary>The diamond of the quest stands in the picture.</summary>
        public bool LastOrreryHasQuestDestinationRing
        {
            get
            {
                Settle();
                return _sky != null && _sky.HasQuest;
            }
        }

        public void ToggleTiltMode() => _sky?.Toggle(TacSimChartSky.Tilt);
        public void ToggleLagRings() => _sky?.Toggle(TacSimChartSky.Rings);
        public void ToggleRoutes() => _sky?.Toggle(TacSimChartSky.Routes);
        public void AdjustZoom(float delta) => _sky?.ZoomBy(delta);
        public void ResetView() => _sky?.ResetView();
    }
}
