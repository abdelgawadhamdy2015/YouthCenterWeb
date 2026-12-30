using AutoMapper;
using YouthCenterWeb.YouthCenterWeb.Application.DTOs.Cups;
using YouthCenterWeb.YouthCenterWeb.Domain.Entities;

namespace YouthCenterWeb.YouthCenterWeb.Application.Mappers;

public class CupProfile : Profile
{
    public CupProfile()
    {
        CreateMap<CreateCupDto, Cup>();

        CreateMap<UpdateCupDto, Cup>();

        CreateMap<Cup, CupDto>()
            .ForMember(
                d => d.ActivityNameAr,
                o => o.MapFrom(s => s.YouthCenterActivity.Activity != null ? s.YouthCenterActivity.Activity.NameAr : string.Empty))
                  .ForMember(
                d => d.ActivityNameEn,
                o => o.MapFrom(s => s.YouthCenterActivity.Activity != null ? s.YouthCenterActivity.Activity.NameEn : string.Empty))
            .ForMember(
                d => d.YouthCenterNameAr,
                o => o.MapFrom(s => s.YouthCenterActivity.YouthCenter != null ? s.YouthCenterActivity.YouthCenter.NameAr : string.Empty))
                .ForMember(
                d => d.YouthCenterNameEn,
                o => o.MapFrom(s => s.YouthCenterActivity.YouthCenter != null ? s.YouthCenterActivity.YouthCenter.NameEn : string.Empty))
            .ForMember(
                d => d.CreatedByAdminName,
                o => o.MapFrom(s => s.CreatedByAdmin != null ? s.CreatedByAdmin.Name : string.Empty))
            .ForMember(
                        d => d.YouthCenterLatitude,
                        o => o.MapFrom(s => s.YouthCenterActivity.YouthCenter != null ? s.YouthCenterActivity.YouthCenter.Latitude : 0))
            .ForMember(
                        d => d.YouthCenterLongitude,
                        o => o.MapFrom(s => s.YouthCenterActivity.YouthCenter != null ? s.YouthCenterActivity.YouthCenter.Longitude : 0));

        CreateMap<Cup, CupDetailDto>()
            .IncludeBase<Cup, CupDto>();

        CreateMap<CupTeam, CupTeamDto>()
            .ForMember(
                d => d.CaptainName,
                o => o.MapFrom(s => s.CaptainUser != null ? s.CaptainUser.Name : string.Empty))
            .ForMember(
                d => d.GroupName,
                o => o.MapFrom(s => s.Group != null ? s.Group.Name : string.Empty))
            .ForMember(
                d => d.GoalDifference,
                o => o.MapFrom(s => s.GoalsFor - s.GoalsAgainst))
            .ForMember(
                d => d.PlayedMatches,
                o => o.MapFrom(s => s.Wins + s.Draws + s.Losses));

        CreateMap<CupTeam, CupStandingDto>()
            .ForMember(
                d => d.TeamId,
                o => o.MapFrom(s => s.Id))
            .ForMember(
                d => d.TeamName,
                o => o.MapFrom(s => s.TeamName))
            .ForMember(
                d => d.GoalDifference,
                o => o.MapFrom(s => s.GoalsFor - s.GoalsAgainst))
            .ForMember(
                d => d.PlayedMatches,
                o => o.MapFrom(s => s.Wins + s.Draws + s.Losses));

        CreateMap<CupGroup, CupGroupDto>();

        CreateMap<CupMatch, CupMatchDto>()
            .ForMember(
                d => d.GroupName,
                o => o.MapFrom(s => s.Group != null ? s.Group.Name : string.Empty))
            .ForMember(
                d => d.TeamAName,
                o => o.MapFrom(s => s.TeamA != null ? s.TeamA.TeamName : string.Empty))
            .ForMember(
                d => d.TeamBName,
                o => o.MapFrom(s => s.TeamB != null ? s.TeamB.TeamName : string.Empty))
            .ForMember(
                d => d.WinnerName,
                o => o.MapFrom(s => s.Winner != null ? s.Winner.TeamName : string.Empty));
        CreateMap<CupPlayer, CupPlayerDto>();

        CreateMap<CupMatchEvent, CupMatchEventDto>()
            .ForMember(d => d.PlayerName, o => o.MapFrom(s => s.Player != null ? s.Player.Name : null))
            .ForMember(d => d.RelatedPlayerName, o => o.MapFrom(s => s.RelatedPlayer != null ? s.RelatedPlayer.Name : null));
    }
}