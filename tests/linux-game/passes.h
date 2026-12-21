// The test game's second kind of world (TESTGAME_PASSES=1): a frame made of the kinds of work a real game's is, to check
// the Lab's card timer (timer/linux/ltl-cardtimer.cpp). In order, each frame: a shadow map (depth only, 2048x2048), a
// g-buffer (4 targets and depth, 1712x960), compute, a copy, a ray tracing structure (where the card can), then the window.
//   TESTGAME_TURNS (20000): how long the compute work is. TESTGAME_STUTTER_S: a slow frame this often, in which a shader
//   is built and 32 MB of video memory are made. TESTGAME_FAULT_S: this long after the start the compute work is sent to
//   write to memory that does not exist, so that the driver really drops the game.
#include "busy.h"
enum { PASS_W = 1712, PASS_H = 960, SHADOW = 2048, TARGETS = 4 };
static struct
{
    bool on, rays; VkDevice dev; VkPhysicalDeviceMemoryProperties mem; VkImage image[TARGETS + 2]; VkImageView view[TARGETS + 2]; VkBuffer out, shape, tree, scratch; uint64_t outAt, shapeAt, scratchAt;
    VkAccelerationStructureKHR as; PFN_vkCmdBuildAccelerationStructuresKHR build; VkShaderModule code; VkPipelineLayout layout; VkPipeline busy; VkDeviceMemory extra; double lastSlow; uint32_t salt;
} P;
static VkDeviceMemory pass_memory(VkMemoryRequirements need, VkMemoryPropertyFlags want, bool address)
{
    uint32_t t = 0; while (!((need.memoryTypeBits >> t & 1) && (P.mem.memoryTypes[t].propertyFlags & want) == want)) t++;
    VkMemoryAllocateFlagsInfo f = { VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_FLAGS_INFO, 0, VK_MEMORY_ALLOCATE_DEVICE_ADDRESS_BIT, 0 }; VkDeviceMemory m;
    VK(vkAllocateMemory(P.dev, &(VkMemoryAllocateInfo){ VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO, address ? &f : 0, need.size, t }, 0, &m)); return m;
}
static VkBuffer pass_buffer(VkDeviceSize size, VkBufferUsageFlags usage, VkMemoryPropertyFlags where, uint64_t *at, void **mapped)
{
    VkBuffer b; VK(vkCreateBuffer(P.dev, &(VkBufferCreateInfo){ VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO, .size = size, .usage = usage | VK_BUFFER_USAGE_SHADER_DEVICE_ADDRESS_BIT }, 0, &b));
    VkMemoryRequirements need; vkGetBufferMemoryRequirements(P.dev, b, &need); VkDeviceMemory m = pass_memory(need, where, true); VK(vkBindBufferMemory(P.dev, b, m, 0)); if (mapped) VK(vkMapMemory(P.dev, m, 0, VK_WHOLE_SIZE, 0, mapped));
    *at = vkGetBufferDeviceAddress(P.dev, &(VkBufferDeviceAddressInfo){ VK_STRUCTURE_TYPE_BUFFER_DEVICE_ADDRESS_INFO, 0, b }); return b;
}
static VkPipeline pass_pipeline(uint32_t salt)
{
    VkSpecializationInfo s = { 1, &(VkSpecializationMapEntry){ 0, 0, 4 }, 4, &salt }; VkPipeline p;
    VK(vkCreateComputePipelines(P.dev, 0, 1, &(VkComputePipelineCreateInfo){ VK_STRUCTURE_TYPE_COMPUTE_PIPELINE_CREATE_INFO, .stage = { VK_STRUCTURE_TYPE_PIPELINE_SHADER_STAGE_CREATE_INFO, .stage = VK_SHADER_STAGE_COMPUTE_BIT, .module = P.code, .pName = "main", .pSpecializationInfo = &s }, .layout = P.layout }, 0, &p)); return p;
}
static void pass_make(VkPhysicalDevice gpu, VkDevice dev, bool rays)
{
    P.dev = dev; P.rays = rays; vkGetPhysicalDeviceMemoryProperties(gpu, &P.mem);
    for (int i = 0; i < TARGETS + 2; i++)
    {
        bool colour = i < TARGETS; int w = i == TARGETS + 1 ? SHADOW : PASS_W, h = i == TARGETS + 1 ? SHADOW : PASS_H; VkFormat format = colour ? VK_FORMAT_R16G16B16A16_SFLOAT : VK_FORMAT_D32_SFLOAT;
        VK(vkCreateImage(dev, &(VkImageCreateInfo){ VK_STRUCTURE_TYPE_IMAGE_CREATE_INFO, .imageType = VK_IMAGE_TYPE_2D, .format = format, .extent = { w, h, 1 }, .mipLevels = 1, .arrayLayers = 1, .samples = 1, .usage = colour ? VK_IMAGE_USAGE_COLOR_ATTACHMENT_BIT | VK_IMAGE_USAGE_TRANSFER_SRC_BIT | VK_IMAGE_USAGE_TRANSFER_DST_BIT : VK_IMAGE_USAGE_DEPTH_STENCIL_ATTACHMENT_BIT }, 0, &P.image[i]));
        VkMemoryRequirements need; vkGetImageMemoryRequirements(dev, P.image[i], &need); VK(vkBindImageMemory(dev, P.image[i], pass_memory(need, VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT, false), 0));
        VK(vkCreateImageView(dev, &(VkImageViewCreateInfo){ VK_STRUCTURE_TYPE_IMAGE_VIEW_CREATE_INFO, .image = P.image[i], .viewType = VK_IMAGE_VIEW_TYPE_2D, .format = format, .subresourceRange = { colour ? VK_IMAGE_ASPECT_COLOR_BIT : VK_IMAGE_ASPECT_DEPTH_BIT, 0, 1, 0, 1 } }, 0, &P.view[i]));
    }
    P.out = pass_buffer(65536, VK_BUFFER_USAGE_STORAGE_BUFFER_BIT, VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT, &P.outAt, 0);
    VK(vkCreateShaderModule(dev, &(VkShaderModuleCreateInfo){ VK_STRUCTURE_TYPE_SHADER_MODULE_CREATE_INFO, .codeSize = sizeof busy_code, .pCode = busy_code }, 0, &P.code));
    VK(vkCreatePipelineLayout(dev, &(VkPipelineLayoutCreateInfo){ VK_STRUCTURE_TYPE_PIPELINE_LAYOUT_CREATE_INFO, .pushConstantRangeCount = 1, .pPushConstantRanges = &(VkPushConstantRange){ VK_SHADER_STAGE_COMPUTE_BIT, 0, 16 } }, 0, &P.layout)); P.busy = pass_pipeline(P.salt = 1);
    if (rays)
    {
        float *corner; P.shape = pass_buffer(36, VK_BUFFER_USAGE_ACCELERATION_STRUCTURE_BUILD_INPUT_READ_ONLY_BIT_KHR, VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT, &P.shapeAt, (void **)&corner);
        memcpy(corner, (float[9]){ 0, 0, 0, 1, 0, 0, 0, 1, 0 }, 36); uint64_t at; P.tree = pass_buffer(1048576, VK_BUFFER_USAGE_ACCELERATION_STRUCTURE_STORAGE_BIT_KHR, VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT, &at, 0); P.scratch = pass_buffer(1048576, VK_BUFFER_USAGE_STORAGE_BUFFER_BIT, VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT, &P.scratchAt, 0);
        PFN_vkCreateAccelerationStructureKHR make = (PFN_vkCreateAccelerationStructureKHR)vkGetDeviceProcAddr(dev, "vkCreateAccelerationStructureKHR"); P.build = (PFN_vkCmdBuildAccelerationStructuresKHR)vkGetDeviceProcAddr(dev, "vkCmdBuildAccelerationStructuresKHR");
        VK(make(dev, &(VkAccelerationStructureCreateInfoKHR){ VK_STRUCTURE_TYPE_ACCELERATION_STRUCTURE_CREATE_INFO_KHR, .buffer = P.tree, .size = 1048576, .type = VK_ACCELERATION_STRUCTURE_TYPE_BOTTOM_LEVEL_KHR }, 0, &P.as));
    }
    printf("passes: a frame like a game's, ray tracing structures %s\n", rays ? "too" : "not on this card"); P.on = true;
}
static void pass_wait(VkCommandBuffer c)
{
    VkMemoryBarrier2 all = { VK_STRUCTURE_TYPE_MEMORY_BARRIER_2, 0, VK_PIPELINE_STAGE_2_ALL_COMMANDS_BIT, VK_ACCESS_2_MEMORY_WRITE_BIT, VK_PIPELINE_STAGE_2_ALL_COMMANDS_BIT, VK_ACCESS_2_MEMORY_READ_BIT | VK_ACCESS_2_MEMORY_WRITE_BIT };
    vkCmdPipelineBarrier2(c, &(VkDependencyInfo){ VK_STRUCTURE_TYPE_DEPENDENCY_INFO, .memoryBarrierCount = 1, .pMemoryBarriers = &all });
}
static void pass_draw(VkCommandBuffer c, int targets, VkImageView depth, int w, int h)
{
    VkRenderingAttachmentInfo colour[TARGETS], d = { VK_STRUCTURE_TYPE_RENDERING_ATTACHMENT_INFO, .imageView = depth, .imageLayout = VK_IMAGE_LAYOUT_GENERAL, .loadOp = VK_ATTACHMENT_LOAD_OP_CLEAR, .clearValue.depthStencil.depth = 1 };
    for (int i = 0; i < targets; i++) colour[i] = (VkRenderingAttachmentInfo){ VK_STRUCTURE_TYPE_RENDERING_ATTACHMENT_INFO, .imageView = P.view[i], .imageLayout = VK_IMAGE_LAYOUT_GENERAL, .loadOp = VK_ATTACHMENT_LOAD_OP_CLEAR };
    vkCmdBeginRendering(c, &(VkRenderingInfo){ VK_STRUCTURE_TYPE_RENDERING_INFO, .renderArea = { { 0, 0 }, { w, h } }, .layerCount = 1, .colorAttachmentCount = targets, .pColorAttachments = colour, .pDepthAttachment = &d });
    VkClearAttachment a[TARGETS + 1] = { { VK_IMAGE_ASPECT_DEPTH_BIT, 0, { .depthStencil.depth = 0.5f } } }; for (int i = 0; i < targets; i++) a[i + 1] = (VkClearAttachment){ VK_IMAGE_ASPECT_COLOR_BIT, i, { .color.float32 = { 1, 0, 1, 1 } } };
    for (int i = 0; i < 40; i++) vkCmdClearAttachments(c, targets + 1, a, 1, &(VkClearRect){ { { 0, 0 }, { w, h - i } }, 0, 1 }); vkCmdEndRendering(c); pass_wait(c);
}
static void pass_frame(VkCommandBuffer c, double sinceStart)
{
    static bool ready; static int slowEvery = -1, faultAt, turns; if (slowEvery < 0) { slowEvery = setting("TESTGAME_STUTTER_S", 0); faultAt = setting("TESTGAME_FAULT_S", 0); turns = setting("TESTGAME_TURNS", 20000); P.lastSlow = sinceStart; }
    if (!ready)
    {
        VkImageMemoryBarrier2 b[TARGETS + 2]; for (int i = 0; i < TARGETS + 2; i++) b[i] = (VkImageMemoryBarrier2){ VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER_2, .dstStageMask = VK_PIPELINE_STAGE_2_ALL_COMMANDS_BIT, .dstAccessMask = VK_ACCESS_2_MEMORY_WRITE_BIT, .newLayout = VK_IMAGE_LAYOUT_GENERAL, .image = P.image[i], .subresourceRange = { i < TARGETS ? VK_IMAGE_ASPECT_COLOR_BIT : VK_IMAGE_ASPECT_DEPTH_BIT, 0, 1, 0, 1 } };
        vkCmdPipelineBarrier2(c, &(VkDependencyInfo){ VK_STRUCTURE_TYPE_DEPENDENCY_INFO, .imageMemoryBarrierCount = TARGETS + 2, .pImageMemoryBarriers = b }); ready = true;
    }
    if (slowEvery && sinceStart - P.lastSlow > slowEvery)
    {
        P.lastSlow = sinceStart; vkDeviceWaitIdle(P.dev); vkDestroyPipeline(P.dev, P.busy, 0); P.busy = pass_pipeline(++P.salt); if (P.extra) vkFreeMemory(P.dev, P.extra, 0);
        P.extra = pass_memory((VkMemoryRequirements){ 32 << 20, 0, ~0u }, VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT, false); usleep(80000); printf("slow frame at %.1f s\n", sinceStart);
    }
    pass_draw(c, 0, P.view[TARGETS + 1], SHADOW, SHADOW); pass_draw(c, TARGETS, P.view[TARGETS], PASS_W, PASS_H);
    struct { uint64_t at; uint32_t turns; } push = { P.outAt, turns }; if (faultAt && sinceStart > faultAt) { push.at = 0x7ff000000000ull; printf("fault: compute sent to memory that does not exist, at %.1f s\n", sinceStart); fflush(stdout); }
    vkCmdBindPipeline(c, VK_PIPELINE_BIND_POINT_COMPUTE, P.busy); vkCmdPushConstants(c, P.layout, VK_SHADER_STAGE_COMPUTE_BIT, 0, 16, &push); vkCmdDispatch(c, 256, 1, 1); pass_wait(c);
    vkCmdCopyImage(c, P.image[0], VK_IMAGE_LAYOUT_GENERAL, P.image[1], VK_IMAGE_LAYOUT_GENERAL, 1, &(VkImageCopy){ { VK_IMAGE_ASPECT_COLOR_BIT, 0, 0, 1 }, { 0 }, { VK_IMAGE_ASPECT_COLOR_BIT, 0, 0, 1 }, { 0 }, { PASS_W, PASS_H, 1 } }); pass_wait(c);
    if (P.rays)
    {
        VkAccelerationStructureGeometryKHR g = { VK_STRUCTURE_TYPE_ACCELERATION_STRUCTURE_GEOMETRY_KHR, .geometryType = VK_GEOMETRY_TYPE_TRIANGLES_KHR, .geometry.triangles = { VK_STRUCTURE_TYPE_ACCELERATION_STRUCTURE_GEOMETRY_TRIANGLES_DATA_KHR, .vertexFormat = VK_FORMAT_R32G32B32_SFLOAT, .vertexData.deviceAddress = P.shapeAt, .vertexStride = 12, .maxVertex = 2, .indexType = VK_INDEX_TYPE_NONE_KHR } };
        VkAccelerationStructureBuildGeometryInfoKHR b = { VK_STRUCTURE_TYPE_ACCELERATION_STRUCTURE_BUILD_GEOMETRY_INFO_KHR, .type = VK_ACCELERATION_STRUCTURE_TYPE_BOTTOM_LEVEL_KHR, .mode = VK_BUILD_ACCELERATION_STRUCTURE_MODE_BUILD_KHR, .dstAccelerationStructure = P.as, .geometryCount = 1, .pGeometries = &g, .scratchData.deviceAddress = (P.scratchAt + 255) & ~255ull };
        const VkAccelerationStructureBuildRangeInfoKHR one = { 1, 0, 0, 0 }, *ranges = &one; P.build(c, 1, &b, &ranges); pass_wait(c);
    }
}
