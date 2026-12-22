// The test game's work beside its drawing, to check the Lab's own counts against (TESTGAME_QUEUES, TESTGAME_RAM_MB):
//   TESTGAME_QUEUES=<MB>: each frame a queue that can only copy and one that can only copy and compute fill a buffer of that
//   size. The game times both itself and prints once a second what share of the time each of them worked.
//   TESTGAME_RAM_MB=<MB>: it keeps that much of the PC's memory for the card.
enum { SIDES = 2 };
static struct { VkQueue q; VkCommandBuffer cmd[2]; VkFence done[2]; VkQueryPool pool; uint32_t family; double busy; bool sent[2]; } side[SIDES]; static double stampNs, sideAt;
static VkBuffer side_memory(VkPhysicalDevice gpu, VkDevice dev, VkDeviceSize size, bool ram)
{
    VkPhysicalDeviceMemoryProperties mem; vkGetPhysicalDeviceMemoryProperties(gpu, &mem); VkBuffer b; VkDeviceMemory m; VK(vkCreateBuffer(dev, &(VkBufferCreateInfo){ VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO, .size = size, .usage = VK_BUFFER_USAGE_TRANSFER_DST_BIT }, 0, &b));
    VkMemoryRequirements need; vkGetBufferMemoryRequirements(dev, b, &need); uint32_t t = 0; while (!(need.memoryTypeBits >> t & 1) || !!(mem.memoryTypes[t].propertyFlags & VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT) == ram || (ram && !(mem.memoryTypes[t].propertyFlags & VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT))) t++;
    VK(vkAllocateMemory(dev, &(VkMemoryAllocateInfo){ VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO, .allocationSize = need.size, .memoryTypeIndex = t }, 0, &m)); VK(vkBindBufferMemory(dev, b, m, 0)); return b;
}
// The families of the two queues: 0 copies only, 1 computes and does not draw. false: this card has none.
static bool side_families(const VkQueueFamilyProperties *fams, uint32_t n)
{
    const VkQueueFlags kinds = VK_QUEUE_GRAPHICS_BIT | VK_QUEUE_COMPUTE_BIT; bool got[SIDES] = { 0 };
    for (uint32_t i = 0; i < n; i++) for (int s = 0; s < SIDES; s++) if (!got[s] && fams[i].timestampValidBits && (fams[i].queueFlags & kinds) == (s ? VK_QUEUE_COMPUTE_BIT : 0) && fams[i].queueFlags & VK_QUEUE_TRANSFER_BIT) { side[s].family = i; got[s] = true; }
    return got[0] && got[1];
}
static void side_make(VkPhysicalDevice gpu, VkDevice dev, VkDeviceSize size)
{
    VkPhysicalDeviceProperties p; vkGetPhysicalDeviceProperties(gpu, &p); stampNs = p.limits.timestampPeriod; sideAt = now();
    for (int s = 0; s < SIDES; s++)
    {
        vkGetDeviceQueue(dev, side[s].family, 0, &side[s].q); VkBuffer to = side_memory(gpu, dev, size, false); VkCommandPool pool;
        VK(vkCreateCommandPool(dev, &(VkCommandPoolCreateInfo){ VK_STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO, .queueFamilyIndex = side[s].family }, 0, &pool)); VK(vkCreateQueryPool(dev, &(VkQueryPoolCreateInfo){ VK_STRUCTURE_TYPE_QUERY_POOL_CREATE_INFO, .queryType = VK_QUERY_TYPE_TIMESTAMP, .queryCount = 4 }, 0, &side[s].pool));
        VK(vkAllocateCommandBuffers(dev, &(VkCommandBufferAllocateInfo){ VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO, .commandPool = pool, .commandBufferCount = 2 }, side[s].cmd));
        for (int f = 0; f < 2; f++)
        {
            VkCommandBuffer c = side[s].cmd[f]; VK(vkCreateFence(dev, &(VkFenceCreateInfo){ VK_STRUCTURE_TYPE_FENCE_CREATE_INFO }, 0, &side[s].done[f])); VK(vkBeginCommandBuffer(c, &(VkCommandBufferBeginInfo){ VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO }));
            vkCmdWriteTimestamp(c, VK_PIPELINE_STAGE_BOTTOM_OF_PIPE_BIT, side[s].pool, f * 2); vkCmdFillBuffer(c, to, 0, VK_WHOLE_SIZE, 7); vkCmdWriteTimestamp(c, VK_PIPELINE_STAGE_BOTTOM_OF_PIPE_BIT, side[s].pool, f * 2 + 1); VK(vkEndCommandBuffer(c));
        }
    }
}
static void side_frame(VkDevice dev, int f)
{
    for (int s = 0; s < SIDES; s++)
    {
        if (side[s].sent[f]) { VK(vkWaitForFences(dev, 1, &side[s].done[f], 1, UINT64_MAX)); uint64_t t[2]; VK(vkGetQueryPoolResults(dev, side[s].pool, f * 2, 2, sizeof t, t, 8, VK_QUERY_RESULT_64_BIT)); side[s].busy += (t[1] - t[0]) * stampNs / 1e9; VK(vkResetFences(dev, 1, &side[s].done[f])); }
        vkResetQueryPool(dev, side[s].pool, f * 2, 2); VK(vkQueueSubmit(side[s].q, 1, &(VkSubmitInfo){ VK_STRUCTURE_TYPE_SUBMIT_INFO, .commandBufferCount = 1, .pCommandBuffers = &side[s].cmd[f] }, side[s].done[f])); side[s].sent[f] = true;
    }
    double t = now(); if (t - sideAt >= 1) { printf("beside the drawing: copying %.1f%%, compute %.1f%%\n", 100 * side[0].busy / (t - sideAt), 100 * side[1].busy / (t - sideAt)); side[0].busy = side[1].busy = 0; sideAt = t; }
}
