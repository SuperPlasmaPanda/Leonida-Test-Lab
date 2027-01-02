// A small game for tests/frame_timer_soft.py: it draws in an X11 window on any Vulkan driver and says of every frame what the frame timer
// must have seen of it. No card is needed. The Python file builds it and tells what is checked.
//   frame-timer-soft counted | remade | two-queues | killed     each line it writes is flushed at once; after "ask" and "done" it waits for a line
//     f <frame> <before its present> <after it> <submits> <swapchain> <before its first submit> <after the card was through with it>   (ns, CLOCK_MONOTONIC)
//     s <width> <height>      its pictures were made again
//     b <ns>                  what the second queue worked, by the game's own time stamps
// With -DCARD the same file is a Vulkan layer that goes under the timer, and gives the one-queue software card a second engine that can only copy:
// its work goes to the driver's only queue, so the stamps are the driver's own, but the two never work at the same moment.
#include <stdbool.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>
#include <unistd.h>
#ifdef CARD
#include <vulkan/vulkan.h>
#include <vulkan/vk_layer.h>
static PFN_vkGetInstanceProcAddr nextI; static PFN_vkGetDeviceProcAddr nextD; static VkInstance instance; static VkDevice device;
static struct { void *loader; VkQueue real; } second;   // (a queue's handle points to the loader's own word)
#define UNDER_I(name) ((PFN_##name)nextI(instance, #name))
#define UNDER_D(name) ((PFN_##name)nextD(device, #name))
static VkQueue real(VkQueue q) { return (void *)q == (void *)&second ? second.real : q; }
static const VkQueueFamilyProperties copies = { VK_QUEUE_TRANSFER_BIT, 1, 64, { 1, 1, 1 } };
static VKAPI_ATTR void VKAPI_CALL families(VkPhysicalDevice card, uint32_t *n, VkQueueFamilyProperties *out)
{
    uint32_t room = *n, has = 0; UNDER_I(vkGetPhysicalDeviceQueueFamilyProperties)(card, &has, 0); if (!out) { *n = has + 1; return; }
    *n = room < has ? room : has; UNDER_I(vkGetPhysicalDeviceQueueFamilyProperties)(card, n, out); if (room > has) out[(*n)++] = copies;
}
static VKAPI_ATTR VkResult VKAPI_CALL createInstance(const VkInstanceCreateInfo *info, const VkAllocationCallbacks *a, VkInstance *out)
{
    VkLayerInstanceCreateInfo *link = (void *)info->pNext; while (!(link->sType == VK_STRUCTURE_TYPE_LOADER_INSTANCE_CREATE_INFO && link->function == VK_LAYER_LINK_INFO)) link = (void *)link->pNext;
    nextI = link->u.pLayerInfo->pfnNextGetInstanceProcAddr; link->u.pLayerInfo = link->u.pLayerInfo->pNext; VkResult r = ((PFN_vkCreateInstance)nextI(0, "vkCreateInstance"))(info, a, out); instance = *out; return r;
}
static VKAPI_ATTR VkResult VKAPI_CALL createDevice(VkPhysicalDevice card, const VkDeviceCreateInfo *info, const VkAllocationCallbacks *a, VkDevice *out)
{
    VkLayerDeviceCreateInfo *link = (void *)info->pNext; while (!(link->sType == VK_STRUCTURE_TYPE_LOADER_DEVICE_CREATE_INFO && link->function == VK_LAYER_LINK_INFO)) link = (void *)link->pNext;
    nextD = link->u.pLayerInfo->pfnNextGetDeviceProcAddr; link->u.pLayerInfo = link->u.pLayerInfo->pNext; VkDeviceCreateInfo mine = *info; mine.queueCreateInfoCount = 1;   // (the game's first is the driver's own)
    VkResult r = UNDER_I(vkCreateDevice)(card, &mine, a, out); device = *out; return r;
}
static VKAPI_ATTR void VKAPI_CALL getQueue(VkDevice d, uint32_t family, uint32_t i, VkQueue *q)
{
    UNDER_D(vkGetDeviceQueue)(d, 0, i, q); if (family) { second.real = *q; second.loader = *(void **)*q; *q = (VkQueue)(void *)&second; }
}
static VKAPI_ATTR VkResult VKAPI_CALL submit(VkQueue q, uint32_t n, const VkSubmitInfo *s, VkFence f) { return UNDER_D(vkQueueSubmit)(real(q), n, s, f); }
static VKAPI_ATTR VkResult VKAPI_CALL submit2(VkQueue q, uint32_t n, const VkSubmitInfo2 *s, VkFence f) { return UNDER_D(vkQueueSubmit2)(real(q), n, s, f); }
// (TEST_LOST: the stamp with this number never comes, as a card's driver was seen to do now and then)
static VKAPI_ATTR VkResult VKAPI_CALL results(VkDevice d, VkQueryPool pool, uint32_t first, uint32_t n, size_t size, void *out, VkDeviceSize step, VkQueryResultFlags how)
{
    VkResult r = UNDER_D(vkGetQueryPoolResults)(d, pool, first, n, size, out, step, how); const char *lost = getenv("TEST_LOST"); uint32_t k = lost ? atoi(lost) : 0;
    if (lost && step == 16 && k >= first && k < first + n) { memset((char *)out + (k - first) * step, 0, step); return VK_NOT_READY; } return r;
}
static VKAPI_ATTR VkResult VKAPI_CALL createPool(VkDevice d, const VkCommandPoolCreateInfo *info, const VkAllocationCallbacks *a, VkCommandPool *out) { VkCommandPoolCreateInfo mine = *info; mine.queueFamilyIndex = 0; return UNDER_D(vkCreateCommandPool)(d, &mine, a, out); }
static const struct { const char *name; void *here; } calls[] = { { "vkCreateInstance", createInstance }, { "vkCreateDevice", createDevice }, { "vkGetPhysicalDeviceQueueFamilyProperties", families }, { "vkGetQueryPoolResults", results }, { "vkGetDeviceQueue", getQueue }, { "vkQueueSubmit", submit }, { "vkQueueSubmit2", submit2 }, { "vkCreateCommandPool", createPool } };
static VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL deviceProc(VkDevice d, const char *name)
{
    if (!strcmp(name, "vkGetDeviceProcAddr")) return (PFN_vkVoidFunction)deviceProc;
    for (size_t i = 3; i < sizeof calls / sizeof *calls; i++) if (!strcmp(name, calls[i].name)) return (PFN_vkVoidFunction)calls[i].here;
    return nextD(d, name);
}
static VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL instanceProc(VkInstance it, const char *name)
{
    if (!strcmp(name, "vkGetInstanceProcAddr")) return (PFN_vkVoidFunction)instanceProc; if (!strcmp(name, "vkGetDeviceProcAddr")) return (PFN_vkVoidFunction)deviceProc;
    for (size_t i = 0; i < sizeof calls / sizeof *calls; i++) if (!strcmp(name, calls[i].name)) return (PFN_vkVoidFunction)calls[i].here;
    return it ? nextI(it, name) : 0;
}
__attribute__((visibility("default"))) VKAPI_ATTR VkResult VKAPI_CALL vkNegotiateLoaderLayerInterfaceVersion(VkNegotiateLayerInterface *v)
{
    v->loaderLayerInterfaceVersion = 2; v->pfnGetInstanceProcAddr = instanceProc; v->pfnGetDeviceProcAddr = deviceProc; v->pfnGetPhysicalDeviceProcAddr = 0; return VK_SUCCESS;
}
#else
#define VK_USE_PLATFORM_XCB_KHR
#include <xcb/xcb.h>
#include <vulkan/vulkan.h>
#define VK(call) do { VkResult r_ = (call); if (r_ < 0) { fprintf(stderr, "%s failed: %d\n", #call, r_); exit(3); } } while (0)
static int64_t now(void) { struct timespec t; clock_gettime(CLOCK_MONOTONIC, &t); return t.tv_sec * 1000000000ll + t.tv_nsec; }
static void told(const char *word) { char line[20]; puts(word); if (!fgets(line, sizeof line, stdin)) exit(4); }
enum { MOST = 16, WORK = 4 };
static VkInstance inst; static VkPhysicalDevice card; static VkDevice dev; static VkQueue queue, beside; static VkSurfaceKHR surf; static xcb_connection_t *x; static xcb_window_t win;
static VkSwapchainKHR chain; static VkImage image[MOST]; static VkSemaphore drawn[MOST]; static uint32_t images;
static VkCommandBuffer cmd[WORK], copy; static VkBuffer big; static VkQueryPool stamps;

static void pictures(int w, int h)
{
    xcb_configure_window(x, win, XCB_CONFIG_WINDOW_WIDTH | XCB_CONFIG_WINDOW_HEIGHT, (uint32_t[]){ w, h }); xcb_flush(x); VkSurfaceCapabilitiesKHR can;
    for (int i = 0; ; i++) { VK(vkGetPhysicalDeviceSurfaceCapabilitiesKHR(card, surf, &can)); if ((int)can.currentExtent.width == w && (int)can.currentExtent.height == h) break; if (i == 2000) { fprintf(stderr, "the window did not become %dx%d\n", w, h); exit(3); } usleep(1000); }
    VkSwapchainKHR old = chain; if (old) VK(vkDeviceWaitIdle(dev));
    VK(vkCreateSwapchainKHR(dev, &(VkSwapchainCreateInfoKHR){ VK_STRUCTURE_TYPE_SWAPCHAIN_CREATE_INFO_KHR, .surface = surf, .minImageCount = can.minImageCount + 1, .imageFormat = VK_FORMAT_B8G8R8A8_UNORM, .imageExtent = can.currentExtent, .imageArrayLayers = 1, .imageUsage = VK_IMAGE_USAGE_TRANSFER_DST_BIT,
        .preTransform = can.currentTransform, .compositeAlpha = VK_COMPOSITE_ALPHA_OPAQUE_BIT_KHR, .presentMode = VK_PRESENT_MODE_IMMEDIATE_KHR, .clipped = 1, .oldSwapchain = old }, 0, &chain));
    if (old) vkDestroySwapchainKHR(dev, old, 0); images = MOST; VK(vkGetSwapchainImagesKHR(dev, chain, &images, image)); printf("s %d %d\n", w, h);
}
static void barrier(VkCommandBuffer c, VkImage it, VkImageLayout from, VkImageLayout to)
{
    vkCmdPipelineBarrier(c, VK_PIPELINE_STAGE_ALL_COMMANDS_BIT, VK_PIPELINE_STAGE_ALL_COMMANDS_BIT, 0, 0, 0, 0, 0, 1, &(VkImageMemoryBarrier){ VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER, 0, VK_ACCESS_MEMORY_WRITE_BIT, VK_ACCESS_MEMORY_WRITE_BIT | VK_ACCESS_MEMORY_READ_BIT, from, to, VK_QUEUE_FAMILY_IGNORED, VK_QUEUE_FAMILY_IGNORED, it, { VK_IMAGE_ASPECT_COLOR_BIT, 0, 1, 0, 1 } });
}

int main(int argc, char **argv)
{
    setvbuf(stdout, 0, _IOLBF, 0); const char *how = argc > 1 ? argv[1] : ""; bool two = !strcmp(how, "two-queues"), remade = !strcmp(how, "remade"), killed = !strcmp(how, "killed");
    x = xcb_connect(0, 0); if (xcb_connection_has_error(x)) { fprintf(stderr, "no X server\n"); return 3; } xcb_screen_t *screen = xcb_setup_roots_iterator(xcb_get_setup(x)).data;
    win = xcb_generate_id(x); xcb_create_window(x, XCB_COPY_FROM_PARENT, win, screen->root, 0, 0, 320, 200, 0, XCB_WINDOW_CLASS_INPUT_OUTPUT, screen->root_visual, 0, 0); xcb_map_window(x, win); xcb_flush(x);
    VK(vkCreateInstance(&(VkInstanceCreateInfo){ VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO, .pApplicationInfo = &(VkApplicationInfo){ VK_STRUCTURE_TYPE_APPLICATION_INFO, .apiVersion = VK_API_VERSION_1_3 }, .enabledExtensionCount = 2, .ppEnabledExtensionNames = (const char *[]){ "VK_KHR_surface", "VK_KHR_xcb_surface" } }, 0, &inst));
    VK(vkCreateXcbSurfaceKHR(inst, &(VkXcbSurfaceCreateInfoKHR){ VK_STRUCTURE_TYPE_XCB_SURFACE_CREATE_INFO_KHR, .connection = x, .window = win }, 0, &surf));
    uint32_t n = 1; VK(vkEnumeratePhysicalDevices(inst, &n, &card)); if (!n) { fprintf(stderr, "no Vulkan driver\n"); return 3; } VkPhysicalDeviceProperties about; vkGetPhysicalDeviceProperties(card, &about);
    VkQueueFamilyProperties fam[8]; n = 8; vkGetPhysicalDeviceQueueFamilyProperties(card, &n, fam); if (two && n < 2) { fprintf(stderr, "the second queue is not there\n"); return 3; } printf("card %s, %u kinds of queue\n", about.deviceName, n);
    float one = 1; VkDeviceQueueCreateInfo q[2] = { { VK_STRUCTURE_TYPE_DEVICE_QUEUE_CREATE_INFO, .queueCount = 1, .pQueuePriorities = &one }, { VK_STRUCTURE_TYPE_DEVICE_QUEUE_CREATE_INFO, .queueFamilyIndex = 1, .queueCount = 1, .pQueuePriorities = &one } };
    VkPhysicalDeviceVulkan13Features f13 = { VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_3_FEATURES, .synchronization2 = 1 };
    VK(vkCreateDevice(card, &(VkDeviceCreateInfo){ VK_STRUCTURE_TYPE_DEVICE_CREATE_INFO, &f13, .queueCreateInfoCount = two ? 2 : 1, .pQueueCreateInfos = q, .enabledExtensionCount = 1, .ppEnabledExtensionNames = (const char *[]){ "VK_KHR_swapchain" } }, 0, &dev));
    vkGetDeviceQueue(dev, 0, 0, &queue); if (two) vkGetDeviceQueue(dev, 1, 0, &beside);

    // The work: buffers filled on the card, 4 MB for each submit beside the picture, 16 MB on the second queue.
    VkMemoryRequirements need; VkPhysicalDeviceMemoryProperties mem; VkDeviceMemory m; const VkDeviceSize MB = 1048576; VK(vkCreateBuffer(dev, &(VkBufferCreateInfo){ VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO, .size = 32 * MB, .usage = VK_BUFFER_USAGE_TRANSFER_DST_BIT }, 0, &big));
    vkGetBufferMemoryRequirements(dev, big, &need); vkGetPhysicalDeviceMemoryProperties(card, &mem); uint32_t t = 0; while (!(need.memoryTypeBits >> t & 1)) t++; VK(vkAllocateMemory(dev, &(VkMemoryAllocateInfo){ VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO, 0, need.size, t }, 0, &m)); VK(vkBindBufferMemory(dev, big, m, 0));
    VkCommandPool pool; VK(vkCreateCommandPool(dev, &(VkCommandPoolCreateInfo){ VK_STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO, .flags = VK_COMMAND_POOL_CREATE_RESET_COMMAND_BUFFER_BIT }, 0, &pool)); VK(vkAllocateCommandBuffers(dev, &(VkCommandBufferAllocateInfo){ VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO, .commandPool = pool, .commandBufferCount = WORK }, cmd));
    for (int i = 1; i < WORK; i++) { VK(vkBeginCommandBuffer(cmd[i], &(VkCommandBufferBeginInfo){ VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO })); vkCmdFillBuffer(cmd[i], big, i * 4 * MB, 4 * MB, i); VK(vkEndCommandBuffer(cmd[i])); }
    VkFence done, copied; VkSemaphore got; VK(vkCreateFence(dev, &(VkFenceCreateInfo){ VK_STRUCTURE_TYPE_FENCE_CREATE_INFO }, 0, &done)); VK(vkCreateFence(dev, &(VkFenceCreateInfo){ VK_STRUCTURE_TYPE_FENCE_CREATE_INFO }, 0, &copied));
    VkSemaphoreCreateInfo si = { VK_STRUCTURE_TYPE_SEMAPHORE_CREATE_INFO }; VK(vkCreateSemaphore(dev, &si, 0, &got)); for (int i = 0; i < MOST; i++) VK(vkCreateSemaphore(dev, &si, 0, &drawn[i]));
    VkCommandPool other = 0; int64_t worked = 0;
    if (two)
    {
        VK(vkCreateCommandPool(dev, &(VkCommandPoolCreateInfo){ VK_STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO, .queueFamilyIndex = 1 }, 0, &other)); VK(vkAllocateCommandBuffers(dev, &(VkCommandBufferAllocateInfo){ VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO, .commandPool = other, .commandBufferCount = 1 }, &copy));
        VK(vkCreateQueryPool(dev, &(VkQueryPoolCreateInfo){ VK_STRUCTURE_TYPE_QUERY_POOL_CREATE_INFO, .queryType = VK_QUERY_TYPE_TIMESTAMP, .queryCount = 2 }, 0, &stamps)); VK(vkBeginCommandBuffer(copy, &(VkCommandBufferBeginInfo){ VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO })); vkCmdResetQueryPool(copy, stamps, 0, 2);
        vkCmdWriteTimestamp(copy, VK_PIPELINE_STAGE_BOTTOM_OF_PIPE_BIT, stamps, 0); vkCmdFillBuffer(copy, big, 16 * MB, 16 * MB, 9); vkCmdWriteTimestamp(copy, VK_PIPELINE_STAGE_BOTTOM_OF_PIPE_BIT, stamps, 1); VK(vkEndCommandBuffer(copy));
    }
    pictures(320, 200); usleep(300000);   // (the timer gets its stamps ready on a thread of its own)

    enum { UNASKED = 40, FRAMES = 240 };
    for (int i = 0; killed || i < FRAMES; i++)
    {
        if (i == UNASKED) told("ask");
        if (remade && i % 12 == 11) { int k = i / 12; pictures(320 + 16 * (k % 5), 200 + 8 * (k % 3)); }
        uint32_t at; VK(vkAcquireNextImageKHR(dev, chain, UINT64_MAX, got, 0, &at)); int64_t begun = now(); int submits = 1;
        // (1 to 4 pieces of work a frame, by the older and the newer call in turns)
        for (int k = 1; k <= i % WORK; k++, submits++)
            if (k & 1) VK(vkQueueSubmit(queue, 1, &(VkSubmitInfo){ VK_STRUCTURE_TYPE_SUBMIT_INFO, .commandBufferCount = 1, .pCommandBuffers = &cmd[k] }, 0));
            else VK(vkQueueSubmit2(queue, 1, &(VkSubmitInfo2){ VK_STRUCTURE_TYPE_SUBMIT_INFO_2, .commandBufferInfoCount = 1, .pCommandBufferInfos = &(VkCommandBufferSubmitInfo){ VK_STRUCTURE_TYPE_COMMAND_BUFFER_SUBMIT_INFO, .commandBuffer = cmd[k] } }, 0));
        if (two) { VK(vkQueueSubmit(beside, 1, &(VkSubmitInfo){ VK_STRUCTURE_TYPE_SUBMIT_INFO, .commandBufferCount = 1, .pCommandBuffers = &copy }, copied)); submits++; }
        VK(vkBeginCommandBuffer(cmd[0], &(VkCommandBufferBeginInfo){ VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO })); barrier(cmd[0], image[at], VK_IMAGE_LAYOUT_UNDEFINED, VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL);
        vkCmdClearColorImage(cmd[0], image[at], VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, &(VkClearColorValue){ .float32 = { i % 7 / 6.f, i % 5 / 4.f, 0, 1 } }, 1, &(VkImageSubresourceRange){ VK_IMAGE_ASPECT_COLOR_BIT, 0, 1, 0, 1 });
        barrier(cmd[0], image[at], VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, VK_IMAGE_LAYOUT_PRESENT_SRC_KHR); VK(vkEndCommandBuffer(cmd[0]));
        VkPipelineStageFlags stage = VK_PIPELINE_STAGE_ALL_COMMANDS_BIT; VK(vkQueueSubmit(queue, 1, &(VkSubmitInfo){ VK_STRUCTURE_TYPE_SUBMIT_INFO, .waitSemaphoreCount = 1, .pWaitSemaphores = &got, .pWaitDstStageMask = &stage, .commandBufferCount = 1, .pCommandBuffers = &cmd[0], .signalSemaphoreCount = 1, .pSignalSemaphores = &drawn[at] }, done));
        int64_t before = now(); VK(vkQueuePresentKHR(queue, &(VkPresentInfoKHR){ VK_STRUCTURE_TYPE_PRESENT_INFO_KHR, .waitSemaphoreCount = 1, .pWaitSemaphores = &drawn[at], .swapchainCount = 1, .pSwapchains = &chain, .pImageIndices = &at })); int64_t after = now();
        VK(vkWaitForFences(dev, 1, &done, 1, UINT64_MAX)); VK(vkResetFences(dev, 1, &done));
        if (two) { VK(vkWaitForFences(dev, 1, &copied, 1, UINT64_MAX)); VK(vkResetFences(dev, 1, &copied)); uint64_t s[2]; VK(vkGetQueryPoolResults(dev, stamps, 0, 2, sizeof s, s, 8, VK_QUERY_RESULT_64_BIT)); if (i >= UNASKED) worked += (int64_t)((s[1] - s[0]) * (double)about.limits.timestampPeriod); }
        printf("f %d %lld %lld %d %u %lld %lld\n", i, (long long)before, (long long)after, submits, (uint32_t)(uintptr_t)chain, (long long)begun, (long long)now());
    }
    if (two) printf("b %lld\n", (long long)worked);
    told("done"); VK(vkDeviceWaitIdle(dev)); vkDestroySwapchainKHR(dev, chain, 0); vkDestroyDevice(dev, 0); vkDestroySurfaceKHR(inst, surf, 0); vkDestroyInstance(inst, 0); xcb_disconnect(x); return 0;
}
#endif
