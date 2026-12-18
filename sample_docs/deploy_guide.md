# FDE 部署指南

FDE 部署前需要确认三件事：应用镜像构建成功、健康检查探针可用、依赖服务（Milvus）可以连通。

部署完成后依次访问 /health、/health/milvus、/smoke-test 三个接口，全部通过说明部署链路正常。
