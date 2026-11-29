using Application.DTO;

using Application.DTO.Generals;

using Application.General;

using Application.Interface.IUsecase;

using Application.Interfaces;

using Application.Usecase;

using AutoMapper;

using CoreMe.Presenter;

using CoreMe.VM;

using Domain.Entity;

using Microsoft.AspNetCore.Authorization;

using Microsoft.AspNetCore.Cors;

using Microsoft.AspNetCore.Mvc;

using Microsoft.EntityFrameworkCore;

using Newtonsoft.Json;

using Presenter;

using System.ComponentModel;

using System.Runtime.InteropServices.Marshalling;



namespace CoreMe.Controllers

{

    [ApiController]

    [Authorize(AuthenticationSchemes = "vc2AuthNorm")]

    [EnableCors("AllowHekmateSubdomains")]

    [Route("admin")]

    public class AdminController : ControllerBase

    {

        private readonly IMapper _mapper;

        private readonly ILogger<TaskController> _logger;

        private readonly IWebHostEnvironment _hosting;

        public IAdminGetUserListUseCase _IAdminGetUserListUseCase { get; }

        public ApiPresenter<AdminGetUserListResponse> _AdminGetUserListResponse { get; }

        public IAdminGetUserRoomListUseCase _IAdminGetUserRoomListUseCase { get; }

        public ApiPresenter<AdminGetUserRoomListResponse> _AdminGetUserRoomListResponse { get; }

        public IAdminCreateRoomUseCase _IAdminCreateRoomUseCase { get; }

        public ApiPresenter<AdminCreateRoomResponse> _AdminCreateRoomResponse { get; }



        public IAdminChangeRoleUseCase _IAdminChangeRoleUseCase { get; }

        public ApiPresenter<AdminChangeRoleResponse> _AdminChangeRoleResponse { get; }

        public IChangeAvatarOfRoomUseCase _IChangeAvatarOfRoomUseCase { get; }

        public ApiPresenter<ChangeAvatarOfRoomResponse> _ChangeAvatarOfRoomResponse { get; }

        public IInsertSlideShowUseCase _IInsertSlideShowUseCase { get; }

        public ApiPresenter<InsertSlideShowResponse> _InsertSlideShowResponse { get; }

        public IGetAllLivesUseCase _IGetAllLivesUseCase { get; }

        public ApiPresenter<GetAllLivesResponse> _GetAllLivesResponse { get; }

        public IEditSlideShowUseCase _IEditSlideShowUseCase { get; }

        public ApiPresenter<EditSlideShowResponse> _EditSlideShowResponse { get; }

        public IGetAllCertificateOfMemberUseCase _IGetAllCertificateOfMemberUseCase { get; }

        public ApiPresenter<GetAllCertificateOfMemberResponse> _GetAllCertificateOfMemberResponse { get; }

        public IGetMembersOfMeetOnlyCertificatedUseCase _IGetMembersOfMeetOnlyCertificatedUseCase { get; }

        public ApiPresenter<GetMembersOfMeetOnlyCertificatedResponse> _GetMembersOfMeetOnlyCertificatedResponse { get; }

        public IGenerateCertificateWithUserMeetIDUseCase _IGenerateCertificateWithUserMeetIDUseCase { get; }

        public ApiPresenter<GenerateCertificateWithUserMeetIDResponse> _GenerateCertificateWithUserMeetIDResponse { get; }

        public IGetPollListAdminUseCase _IGetPollListAdminUseCase { get; }

        public ApiPresenter<GetPollListAdminResponse> _GetPollListAdminResponse { get; }

        public IAddPollQuizUseCase _IAddPollQuizUseCase { get; }

        public ApiPresenter<AddPollQuizResponse> _AddPollQuizResponse { get; }

        public IGetPollReportUseCase _IGetPollReportUseCase { get; }

        public ApiPresenter<GetPollReportResponse> _GetPollReportResponse { get; }

        public IGetAllRoomsUseCase _IGetAllRoomsUseCase { get; }

        public ApiPresenter<GetAllRoomsResponse> _GetAllRoomsResponse { get; }

        public IGetAllRoomsMiniUseCase _IGetAllRoomsMiniUseCase { get; }

        public ApiPresenter<GetAllRoomsMiniResponse> _GetAllRoomsMiniResponse { get; }

        public IGetAllMeetingUseCase _IGetAllMeetingUseCase { get; }

        public ApiPresenter<GetAllMeetingResponse> _GetAllMeetingResponse { get; }

        public IGetUserMeetLogsUseCase _IGetUserMeetLogsUseCase { get; }

        public ApiPresenter<GetUserMeetLogsResponse> _GetUserMeetLogsResponse { get; }

        public readonly IDBContext _db;



        public AdminController(IMapper mapper,

                               ILogger<TaskController> logger,

                               IWebHostEnvironment hosting,

                               IAdminGetUserListUseCase iAdminGetUserListUseCase,

                               ApiPresenter<AdminGetUserListResponse> adminGetUserListResponse,

                               IAdminGetUserRoomListUseCase iAdminGetUserRoomListUseCase,

                               ApiPresenter<AdminGetUserRoomListResponse> adminGetUserRoomListResponse,

                               IAdminCreateRoomUseCase iAdminCreateRoomUseCase,

                               ApiPresenter<AdminCreateRoomResponse> adminCreateRoomResponse,

                               IAdminChangeRoleUseCase iAdminChangeRoleUseCase,

                               ApiPresenter<AdminChangeRoleResponse> adminChangeRoleResponse,

                               IChangeAvatarOfRoomUseCase iChangeAvatarOfRoomUseCase,

                               ApiPresenter<ChangeAvatarOfRoomResponse> changeAvatarOfRoomResponse,

                               IInsertSlideShowUseCase iInsertSlideShowUseCase,

                               ApiPresenter<InsertSlideShowResponse> insertSlideShowResponse,

                               IGetAllLivesUseCase iGetAllLivesUseCase,

                               ApiPresenter<GetAllLivesResponse> getAllLivesResponse,

                               IEditSlideShowUseCase iEditSlideShowUseCase,

                               ApiPresenter<EditSlideShowResponse> editSlideShowResponse,

                               IGetAllCertificateOfMemberUseCase iGetAllCertificateOfMemberUseCase,

                               ApiPresenter<GetAllCertificateOfMemberResponse> getAllCertificateOfMemberResponse,

                               IGetMembersOfMeetOnlyCertificatedUseCase iGetMembersOfMeetOnlyCertificatedUseCase,

                               ApiPresenter<GetMembersOfMeetOnlyCertificatedResponse> getMembersOfMeetOnlyCertificatedResponse,

                               IGenerateCertificateWithUserMeetIDUseCase iGenerateCertificateWithUserMeetIDUseCase,

                               ApiPresenter<GenerateCertificateWithUserMeetIDResponse> generateCertificateWithUserMeetIDResponse,

                               IGetPollListAdminUseCase iGetPollListAdminUseCase,

                               ApiPresenter<GetPollListAdminResponse> getPollListAdminResponse,

                               IAddPollQuizUseCase iAddPollQuizUseCase,

                               ApiPresenter<AddPollQuizResponse> addPollQuizResponse,

                               IGetPollReportUseCase iGetPollReportUseCase,

                               ApiPresenter<GetPollReportResponse> getPollReportResponse,

                               IGetAllRoomsUseCase iGetAllRoomsUseCase,

                               ApiPresenter<GetAllRoomsResponse> getAllRoomsResponse,

                               IGetAllRoomsMiniUseCase iGetAllRoomsMiniUseCase,

                               ApiPresenter<GetAllRoomsMiniResponse> getAllRoomsMiniResponse,

                               IGetAllMeetingUseCase iGetAllMeetingUseCase,

                               ApiPresenter<GetAllMeetingResponse> getAllMeetingResponse,

                               IGetUserMeetLogsUseCase iGetUserMeetLogsUseCase,

                               ApiPresenter<GetUserMeetLogsResponse> getUserMeetLogsResponse,

                               IDBContext db)

        {

            _mapper = mapper;

            _logger = logger;

            _hosting = hosting;

            _IAdminGetUserListUseCase = iAdminGetUserListUseCase;

            _AdminGetUserListResponse = adminGetUserListResponse;

            _IAdminGetUserRoomListUseCase = iAdminGetUserRoomListUseCase;

            _AdminGetUserRoomListResponse = adminGetUserRoomListResponse;

            _IAdminCreateRoomUseCase = iAdminCreateRoomUseCase;

            _AdminCreateRoomResponse = adminCreateRoomResponse;

            _IAdminChangeRoleUseCase = iAdminChangeRoleUseCase;

            _AdminChangeRoleResponse = adminChangeRoleResponse;

            _IChangeAvatarOfRoomUseCase = iChangeAvatarOfRoomUseCase;

            _ChangeAvatarOfRoomResponse = changeAvatarOfRoomResponse;

            _IInsertSlideShowUseCase = iInsertSlideShowUseCase;

            _InsertSlideShowResponse = insertSlideShowResponse;

            _IGetAllLivesUseCase = iGetAllLivesUseCase;

            _GetAllLivesResponse = getAllLivesResponse;

            _IEditSlideShowUseCase = iEditSlideShowUseCase;

            _EditSlideShowResponse = editSlideShowResponse;

            _IGetAllCertificateOfMemberUseCase = iGetAllCertificateOfMemberUseCase;

            _GetAllCertificateOfMemberResponse = getAllCertificateOfMemberResponse;

            _IGetMembersOfMeetOnlyCertificatedUseCase = iGetMembersOfMeetOnlyCertificatedUseCase;

            _GetMembersOfMeetOnlyCertificatedResponse = getMembersOfMeetOnlyCertificatedResponse;

            _IGenerateCertificateWithUserMeetIDUseCase = iGenerateCertificateWithUserMeetIDUseCase;

            _GenerateCertificateWithUserMeetIDResponse = generateCertificateWithUserMeetIDResponse;

            _IGetPollListAdminUseCase = iGetPollListAdminUseCase;

            _GetPollListAdminResponse = getPollListAdminResponse;

            _IAddPollQuizUseCase = iAddPollQuizUseCase;

            _AddPollQuizResponse = addPollQuizResponse;

            _IGetPollReportUseCase = iGetPollReportUseCase;

            _GetPollReportResponse = getPollReportResponse;

            _IGetAllRoomsUseCase = iGetAllRoomsUseCase;

            _GetAllRoomsResponse = getAllRoomsResponse;

            _IGetAllRoomsMiniUseCase = iGetAllRoomsMiniUseCase;

            _GetAllRoomsMiniResponse = getAllRoomsMiniResponse;

            _IGetAllMeetingUseCase = iGetAllMeetingUseCase;

            _GetAllMeetingResponse = getAllMeetingResponse;

            _IGetUserMeetLogsUseCase = iGetUserMeetLogsUseCase;

            _GetUserMeetLogsResponse = getUserMeetLogsResponse;

            _db = db;

        }



        [HttpGet("/user/AdminGetUserList")]

        [Authorize(AuthenticationSchemes = "vc2AuthNorm")]

        public async Task<IActionResult> AdminGetUserList(int page, int count, OrderBy o, string? q)

        {

            var req = new AdminGetUserListRequest

            {

                GeneralHeaders = HttpContext.GetGeneralHeaders(),

                Count = count,

                Page = page,

                OrderBy = o,

                Query = q

            };

            await _IAdminGetUserListUseCase.handleAsync(req, _AdminGetUserListResponse);

            return _AdminGetUserListResponse.jsonContentResult;

        }

        [HttpGet("/user/AdminGetUserRoomList")]

        [Authorize(AuthenticationSchemes = "vc2AuthNorm")]

        public async Task<IActionResult> AdminGetUserRoomList(int page, int count, OrderBy o, long uid, string? q)

        {

            await _IAdminGetUserRoomListUseCase.handleAsync(new AdminGetUserRoomListRequest

            {

                GeneralHeaders = HttpContext.GetGeneralHeaders(),

                Count = count,

                Page = page,

                OrderBy = o,

                OwnerID = uid,

                Query = q

            }, _AdminGetUserRoomListResponse);

            return _AdminGetUserRoomListResponse.jsonContentResult;

        }

        [HttpPost("/user/AdminCreateRoom")]

        [Authorize(AuthenticationSchemes = "vc2AuthNorm")]

        public async Task<IActionResult> AdminCreateRoom(AdminCreateRoomVM vm)

        {

            AdminCreateRoomRequest req = _mapper.Map<AdminCreateRoomRequest>(vm);

            req.GeneralHeaders = HttpContext.GetGeneralHeaders();

            await _IAdminCreateRoomUseCase.handleAsync(req, _AdminCreateRoomResponse);

            return _AdminCreateRoomResponse.jsonContentResult;

        }

        [HttpPost("/user/AdminChangeRole")]

        [Authorize(AuthenticationSchemes = "vc2AuthNorm")]

        public async Task<IActionResult> AdminChangeRole(AdminChangeRoleVM vm)

        {

            AdminChangeRoleRequest req = _mapper.Map<AdminChangeRoleRequest>(vm);

            req.GeneralHeaders = HttpContext.GetGeneralHeaders();

            await _IAdminChangeRoleUseCase.handleAsync(req, _AdminChangeRoleResponse);

            return _AdminChangeRoleResponse.jsonContentResult;

        }

        [HttpPost("/user/ChangeAvatarOfRoom")]

        [Authorize(AuthenticationSchemes = "vc2AuthNorm")]

        [Consumes("application/json", "multipart/form-data", "application/x-www-form-urlencoded")]

        public async Task<IActionResult> ChangeAvatarOfRoom()

        {

            ChangeAvatarOfRoomRequest req = new();

            if (Request.HasFormContentType)

            {

                var form = await Request.ReadFormAsync();

                req.RoomID = form["roomID"].ToString();

                if (string.IsNullOrEmpty(req.RoomID)) req.RoomID = form["RoomID"].ToString();

                req.AvatarPath = form["avatarPath"].ToString();

                if (string.IsNullOrEmpty(req.AvatarPath)) req.AvatarPath = form["AvatarPath"].ToString();

                if (form.Files.Count > 0)

                {

                    req.AvatarFile = form.Files.GetFile("avatarFile") ?? form.Files.GetFile("AvatarFile") ?? form.Files[0];

                }

            }

            else

            {

                using var reader = new StreamReader(Request.Body);

                var body = await reader.ReadToEndAsync();

                if (!string.IsNullOrEmpty(body))

                {

                    var vm = JsonConvert.DeserializeObject<ChangeAvatarOfRoomVM>(body);

                    if (vm != null)

                    {

                        req.RoomID = vm.RoomID;

                        req.AvatarPath = vm.AvatarPath;

                    }

                }

            }

            req.GeneralHeaders = HttpContext.GetGeneralHeaders();

            await _IChangeAvatarOfRoomUseCase.handleAsync(req, _ChangeAvatarOfRoomResponse);

            return _ChangeAvatarOfRoomResponse.jsonContentResult;

        }



        [HttpPost("/user/InsertSlideShow")]

        [Authorize(AuthenticationSchemes = "vc2AuthNorm")]

        public async Task<IActionResult> InsertSlideShow(InsertSlideShowVM vm)

        {

            InsertSlideShowRequest req = _mapper.Map<InsertSlideShowRequest>(vm);

            req.GeneralHeaders = HttpContext.GetGeneralHeaders();

            await _IInsertSlideShowUseCase.handleAsync(req, _InsertSlideShowResponse);

            return _InsertSlideShowResponse.jsonContentResult;

        }



        [HttpPost("/user/EditSlideShow")]

        [Authorize(AuthenticationSchemes = "vc2AuthNorm")]

        public async Task<IActionResult> EditSlideShow(EditSlideShowVM vm)

        {

            EditSlideShowRequest req = _mapper.Map<EditSlideShowRequest>(vm);

            req.GeneralHeaders = HttpContext.GetGeneralHeaders();

            await _IEditSlideShowUseCase.handleAsync(req, _EditSlideShowResponse);

            return _EditSlideShowResponse.jsonContentResult;

        }



        [HttpGet("/room/GetAllCertificateOfMember/{idroom}")]

        [Authorize(AuthenticationSchemes = "vc2AuthNorm")]

        public async Task<IActionResult> GetAllCertificateOfMember([FromRoute] string idroom)

        {

            GetAllCertificateOfMemberRequest req = new GetAllCertificateOfMemberRequest

            {

                ID = idroom,

                Page = 0,

                Count = 5000

            };

            req.GeneralHeaders = HttpContext.GetGeneralHeaders();

            await _IGetAllCertificateOfMemberUseCase.handleAsync(req, _GetAllCertificateOfMemberResponse);

            return _GetAllCertificateOfMemberResponse.jsonContentResult;

        }



        [HttpGet("/room/GetMembersOfMeetOnlyCertificated/{id}")]

        [Authorize(AuthenticationSchemes = "vc2AuthNorm")]

        public async Task<IActionResult> GetMembersOfMeetOnlyCertificated([FromRoute] string id)

        {

            GetMembersOfMeetOnlyCertificatedRequest req = new GetMembersOfMeetOnlyCertificatedRequest

            {

                ID = id,

                Page = 0,

                Count = 5000

            };

            req.GeneralHeaders = HttpContext.GetGeneralHeaders();

            await _IGetMembersOfMeetOnlyCertificatedUseCase.handleAsync(req, _GetMembersOfMeetOnlyCertificatedResponse);

            return _GetMembersOfMeetOnlyCertificatedResponse.jsonContentResult;

        }

        [HttpGet("/room/GenerateCertificateWithUserMeetID/{umid}")]

        [Authorize(AuthenticationSchemes = "vc2AuthNorm")]

        public async Task<IActionResult> GenerateCertificateWithUserMeetID(

            [FromRoute] long umid,

            [FromQuery] string? nationalCode = null,

            [FromQuery] string? phone = null,

            [FromQuery] bool? isMale = null,

            [FromQuery] string? name = null)

        {

            GenerateCertificateWithUserMeetIDRequest req = new GenerateCertificateWithUserMeetIDRequest

            {

                ID = umid,

                NationalCode = nationalCode,

                Phone = phone,

                IsMale = isMale ?? true,

                Name = name,

                Page = 0,

                Count = 5000

            };

            req.GeneralHeaders = HttpContext.GetGeneralHeaders();

            await _IGenerateCertificateWithUserMeetIDUseCase.handleAsync(req, _GenerateCertificateWithUserMeetIDResponse);

            return _GenerateCertificateWithUserMeetIDResponse.jsonContentResult;

        }



        [HttpPost("/room/GenerateCertificateWithUserMeetID")]

        [Authorize(AuthenticationSchemes = "vc2AuthNorm")]

        public async Task<IActionResult> GenerateCertificateWithUserMeetIDPost([FromBody] AdminGenerateCertificateVM vm)

        {

            GenerateCertificateWithUserMeetIDRequest req = new GenerateCertificateWithUserMeetIDRequest

            {

                ID = vm.ID,

                NationalCode = vm.NationalCode,

                Phone = vm.Phone,

                IsMale = vm.IsMale ?? true,

                MeetID = vm.MeetID,

                Name = vm.Name,

                Page = 0,

                Count = 5000

            };

            req.GeneralHeaders = HttpContext.GetGeneralHeaders();

            await _IGenerateCertificateWithUserMeetIDUseCase.handleAsync(req, _GenerateCertificateWithUserMeetIDResponse);

            return _GenerateCertificateWithUserMeetIDResponse.jsonContentResult;

        }

        [HttpGet("poll/GetPollListAdmin/")]

        [Authorize(AuthenticationSchemes = "vc2AuthNorm")]

        public async Task<IActionResult> GetPollListAdmin()

        {

            GetPollListAdminRequest req = new GetPollListAdminRequest

            {

                Page = 0,

                Count = 5000

            };

            req.GeneralHeaders = HttpContext.GetGeneralHeaders();

            await _IGetPollListAdminUseCase.handleAsync(req, _GetPollListAdminResponse);

            return _GetPollListAdminResponse.jsonContentResult;

        }

        [Authorize(AuthenticationSchemes = "vc2AuthNorm")]

        [HttpGet("/admin/GetLives")]

        public async Task<IActionResult> GetLives([FromQuery] string q = "")

        {

            GetAllLivesRequest req = new GetAllLivesRequest

            {

                Query = q

            };

            req.GeneralHeaders = HttpContext.GetGeneralHeaders();

            await _IGetAllLivesUseCase.handleAsync(req, _GetAllLivesResponse);

            return _GetAllLivesResponse.jsonContentResult;

        }

        [HttpGet("/admin/GetAllRooms")]

        [Authorize(AuthenticationSchemes = "vc2AuthNorm")]

        public async Task<IActionResult> GetAllRooms([FromQuery] string q = "", [FromQuery] string username = null)

        {

            GetAllRoomsRequest req = new GetAllRoomsRequest

            {

                Query = q,

                UserName = username

            };

            req.GeneralHeaders = HttpContext.GetGeneralHeaders();

            await _IGetAllRoomsUseCase.handleAsync(req, _GetAllRoomsResponse);

            return _GetAllRoomsResponse.jsonContentResult;

        }

        [HttpGet("/admin/GetAllRoomsMini")]

        [Authorize(AuthenticationSchemes = "vc2AuthNorm")]

        public async Task<IActionResult> GetAllRoomsMini([FromQuery] string q = "", [FromQuery] string username = null)

        {

            GetAllRoomsMiniRequest req = new GetAllRoomsMiniRequest

            {

                Query = q,

                UserName = username

            };

            req.GeneralHeaders = HttpContext.GetGeneralHeaders();

            await _IGetAllRoomsMiniUseCase.handleAsync(req, _GetAllRoomsMiniResponse);

            return _GetAllRoomsMiniResponse.jsonContentResult;

        }





        [HttpPost("poll/AddPollQuiz")]

        [Authorize(AuthenticationSchemes = "vc2AuthNorm")]

        public async Task<IActionResult> AddPollQuiz(AddPollQuizVM vm)

        {

            AddPollQuizRequest req = new AddPollQuizRequest

            {

                Question = vm.Question,

                AnsPollRequestJSONs = vm.AnsPollRequestJSONs,

                Type = vm.Type,

                Page = 0,

                Count = 5000

            };

            req.GeneralHeaders = HttpContext.GetGeneralHeaders();

            await _IAddPollQuizUseCase.handleAsync(req, _AddPollQuizResponse);

            return _AddPollQuizResponse.jsonContentResult;

        }





        [HttpGet("poll/GetPollReport")]

        [Authorize(AuthenticationSchemes = "vc2AuthNorm")]

        public async Task<IActionResult> GetPollReport([FromQuery] GetPollReportVM vm)

        {

            GetPollReportRequest req = _mapper.Map<GetPollReportRequest>(vm);



            req.GeneralHeaders = HttpContext.GetGeneralHeaders();

            await _IGetPollReportUseCase.handleAsync(req, _GetPollReportResponse);

            return _GetPollReportResponse.jsonContentResult;

        }

        [HttpGet("poll/GetGlobalPollReport")]
        [Authorize(AuthenticationSchemes = "vc2AuthNorm")]
        public async Task<IActionResult> GetGlobalPollReport(
            [FromServices] Application.Services.IAdminPollReportService pollReportService,
            [FromQuery] long? qid = null,
            [FromQuery] string? roomFriendlyId = null,
            [FromQuery] string? meetId = null,
            [FromQuery] DateTime? fromDate = null,
            [FromQuery] DateTime? toDate = null,
            [FromQuery] string? search = null,
            [FromQuery] bool includeInactive = false)
        {
            var headers = HttpContext.GetGeneralHeaders();
            var filter = new GlobalPollReportFilterDTO
            {
                QID = qid,
                RoomFriendlyId = roomFriendlyId,
                MeetId = meetId,
                FromDate = fromDate,
                ToDate = toDate,
                Search = search,
                IncludeInactive = includeInactive
            };

            var result = await pollReportService.GetGlobalPollReportAsync(headers?.UserTBL, filter);
            return Ok(result);
        }

        [HttpPost("poll/TogglePollStatus/{id}")]
        [Authorize(AuthenticationSchemes = "vc2AuthNorm")]
        public async Task<IActionResult> TogglePollStatus(
            long id,
            [FromServices] Application.Services.IAdminPollReportService pollReportService,
            [FromBody] PollStatusUpdateDTO? dto = null)
        {
            var headers = HttpContext.GetGeneralHeaders();
            var result = await pollReportService.TogglePollStatusAsync(headers?.UserTBL, id, dto?.Status);
            return Ok(result);
        }

        [HttpPost("poll/UpdatePollQuiz/{id}")]
        [Authorize(AuthenticationSchemes = "vc2AuthNorm")]
        public async Task<IActionResult> UpdatePollQuiz(
            long id,
            [FromBody] PollQuizUpdateDTO dto,
            [FromServices] Application.Services.IAdminPollReportService pollReportService)
        {
            var headers = HttpContext.GetGeneralHeaders();
            var result = await pollReportService.UpdatePollQuizAsync(headers?.UserTBL, id, dto);
            return Ok(result);
        }

        [HttpPost("poll/DeletePollQuiz/{id}")]
        [Authorize(AuthenticationSchemes = "vc2AuthNorm")]
        public async Task<IActionResult> DeletePollQuiz(
            long id,
            [FromServices] Application.Services.IAdminPollReportService pollReportService)
        {
            var headers = HttpContext.GetGeneralHeaders();
            var result = await pollReportService.DeletePollQuizAsync(headers?.UserTBL, id);
            return Ok(result);
        }





        [HttpGet("/admin/GetAllMeeting")]

        [Authorize(AuthenticationSchemes = "vc2AuthNorm")]

        public async Task<IActionResult> GetAllMeeting([FromQuery] string q = "", [FromQuery] string username = null, [FromQuery] int page = 1, [FromQuery] int count = 10)

        {

            GetAllMeetingRequest req = new GetAllMeetingRequest

            {

                Query = q,

                UserName = username,

                Page = page - 1,

                Count = count,



            };

            req.GeneralHeaders = HttpContext.GetGeneralHeaders();

            await _IGetAllMeetingUseCase.handleAsync(req, _GetAllMeetingResponse);

            return _GetAllMeetingResponse.jsonContentResult;

        }



        [HttpGet("/usermeet/GetUserMeetLogs")]

        [Authorize(AuthenticationSchemes = "vc2AuthNorm")]

        public async Task<IActionResult> GetUserMeetLogs([FromQuery] long umid, [FromQuery] int page = 1, [FromQuery] int count = 10)

        {

            GetUserMeetLogsRequest req = new GetUserMeetLogsRequest

            {

                UserMeetID = umid,

                Page = page - 1,

                Count = count,



            };

            req.GeneralHeaders = HttpContext.GetGeneralHeaders();

            await _IGetUserMeetLogsUseCase.handleAsync(req, _GetUserMeetLogsResponse);

            return _GetUserMeetLogsResponse.jsonContentResult;

        }















        #region logical

        [HttpGet("/user/RoomRelatedBy")]

        [Authorize(AuthenticationSchemes = "vc2AuthNorm")]

        public async Task<IActionResult> RoomRelatedBy([FromQuery] long uid)

        {

            var head = HttpContext.GetGeneralHeaders();

            if (!head.UserTBL.VerifyUserPermissions("see_relatedrooms"))

            {

                return BadRequest("No permission 404");

            }

            var rels = _db.RoomTBLToUserTBLs.Where(e => e.ParticipatorTBL.ID == uid && e.Type == MainEntity_Types.ROOMTOUSER_ADMIN)

                .Include(e => e.RoomTBL).ThenInclude(e => e.OwnerTBL).Include(e => e.ParticipatorTBL).Select(e => new

                {

                    e.RoomTBL.ID,

                    e.RoomTBL.Title,

                    e.RoomTBL.FriendlyID,

                    e.DateInsert,

                    owner = e.RoomTBL.OwnerTBL.GetName(),

                    ownerID = e.RoomTBL.OwnerTBL.ID

                }).ToList();

            var ownerRooms = _db.RoomTBLs.Where(e => e.IDOwnerTBL == uid && e.Status != MainEntity_Status.Delete).Select(e => new

            {

                e.ID,

                e.DateInsert,

                e.Title,

            }).ToList();

            return Ok(new

            {

                ownerRooms,

                rels,

                status = 200,

                message = "ok"

            });

        }



        [HttpPost("/user/AddToRooms")]

        [Authorize(AuthenticationSchemes = "vc2AuthNorm")]

        public async Task<IActionResult> AddToRooms([FromQuery][DefaultValue(62379)] long uid, [FromBody] AddToRoomsVM vm)

        {

            var head = HttpContext.GetGeneralHeaders();

            if (!head.UserTBL.VerifyUserPermissions("add_relatedrooms"))

            {

                return BadRequest("No permission 404");

            }

            var user = await _db.UserTBLs.FindAsync(uid);

            if (user == null)

            {

                return BadRequest("No permission 404");

            }

            var list = _db.RoomTBLToUserTBLs.Where(e => e.ParticipatorTBL.ID == uid).ToList();

            _db.RemoveRange(list);

            _db.SaveChanges();

            foreach (var v in vm.FriendlyIDs)

            {



                _db.RoomTBLToUserTBLs.Add(new RoomTBLToUserTBL

                {

                    Type = vm.Type,

                    UUIDParticipatorTBL = user.UUID,

                    FriendlyID = v,

                    Status = MainEntity_Status.Enabled,

                    FriendlyIDRoomTBL = "",

                });

            }

            _db.SaveChanges();

    

            return Ok(new

            {

                status = 200,

                message = "ok"

            });

        }



        #endregion

    }





}

