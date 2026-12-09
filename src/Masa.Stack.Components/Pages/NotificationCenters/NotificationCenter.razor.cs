// Copyright (c) MASA Stack All rights reserved.
// Licensed under the Apache License. See LICENSE.txt in the project root for license information.

using Masa.Stack.Components.NotificationCenters;

namespace Masa.Stack.Components;

public partial class NotificationCenter : MasaComponentBase
{
    [Inject]
    public NoticeState NoticeState { get; set; } = default!;

    [Parameter]
    public string MessageId { get; set; }

    private NotificationLeft _messageLeftRef = default!;
    private NotificationRight _messageRightRef = default!;
    private bool _detailShow = false;
    private Guid _messageId;
    private ChannelModel? _channel;

    protected override void OnParametersSet()
    {
        // 路由 {MessageId} 没有约束，/notification-center/abc 也会匹配进来；
        // 非法 Guid 不能让页面崩，按「未选中消息」处理（与 MessageId 为空的表现一致）。
        if (Guid.TryParse(MessageId, out var messageId))
        {
            _messageId = messageId;
            _detailShow = true;
        }
        else
        {
            _messageId = default;
            _detailShow = false;
        }
    }

    private void HandleListItemClick(Guid messageId)
    {
        _messageId = messageId;
        _detailShow = true;
    }

    private void HandleDetailBack()
    {
        _detailShow = false;
    }

    private async void HandleChannelClick(ChannelModel? channel)
    {
        _channel = channel;
        _detailShow = false;
    }

    private async Task HandleAllRead()
    {
        await _messageLeftRef.LoadData();
    }

    private async Task HandleOnOk()
    {
        await _messageLeftRef.LoadData();
        await _messageRightRef.LoadData();
        await LoadNotices();
    }

    private async Task LoadNotices()
    {
        GetNoticeListModel _queryParam = new();
        var dtos = await McClient.WebsiteMessageService.GetNoticeListAsync(_queryParam);
        NoticeState.SetNotices(dtos);
    }
}
